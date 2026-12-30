using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>通过 Linux 和 macOS 的 CUPS 客户端查询队列、提交布局打印指令或已有 PDF 文件。</summary>
internal sealed class CupsPrintBackend : IPrinterDiscovery
{
    private readonly Func<ProcessStartInfo, CancellationToken, Task<(int ExitCode, string Output, string Error)>> _run;

    /// <summary>创建系统后端。实际调用前不访问打印服务。</summary>
    internal CupsPrintBackend() : this(CupsCommand.RunAsync) { }

    /// <summary>注入进程执行函数，以便在无 CUPS 的机器上验证命令与回执。</summary>
    /// <param name="run">一次执行的退出码、标准输出和错误输出。不得自动重试。</param>
    internal CupsPrintBackend(Func<ProcessStartInfo, CancellationToken, Task<(int ExitCode, string Output, string Error)>> run)
        => _run = run;

    /// <inheritdoc />
    public async Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        var command = CupsCommand.Create("lpstat");
        command.ArgumentList.Add("-p");
        command.ArgumentList.Add("-d");
        var result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        // 未配置队列时，部分 CUPS 版本会向 stderr 写出 IPP_NOT_FOUND 并返回 1。
        if (result.ExitCode == 1 && result.Error.Trim() is "lpstat: No destinations added." or "lpstat: No destinations added") return [];
        if (result.ExitCode != 0)
            throw new PrintException($"CUPS 打印机枚举失败（lpstat 退出码 {result.ExitCode}），请检查打印服务与访问权限。");

        const string defaultPrefix = "system default destination: ";
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        string? defaultName = null;
        bool recognized = false;
        foreach (string line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith(defaultPrefix, StringComparison.Ordinal))
            {
                recognized = true;
                defaultName = line[defaultPrefix.Length..].Trim();
            }
            else if (line.TrimEnd() == "no system default destination")
                recognized = true;
            else if (line.StartsWith("printer ", StringComparison.Ordinal))
            {
                // CUPS 的队列名不含空格，名称后是状态；忽略缩进的故障描述。
                int end = line.IndexOf(' ', "printer ".Length);
                if (end > "printer ".Length) names.Add(line["printer ".Length..end]);
            }
        }

        if (!recognized && names.Count == 0 && !string.IsNullOrWhiteSpace(result.Output))
            throw new PrintException("无法识别 CUPS 队列列表，请检查 lpstat 版本和消息语言。");

        return names.Select(name => new PrinterInfo
            {
                Name = name,
                IsDefault = string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase)
            })
            .OrderByDescending(printer => printer.IsDefault)
            .ThenBy(printer => printer.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>按当前用户的默认目标或指定队列提交一份完整文件，等待 CUPS 读完后再返回。</summary>
    /// <param name="job">平台服务已校验存在性的 PDF 任务，显式选项须符合队列约定。</param>
    /// <param name="cancellationToken">启动前可取消。启动后等待提交结果，避免重复提交。</param>
    /// <returns>客户端提交回执，不证明打印机已出纸。</returns>
    public Task<PrintResult> PrintPdfAsync(PrintJob job, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QueuePrintOptions.Validate(job.Options);
        return SubmitFileAsync(job.FilePath, job.Options, cancellationToken);
    }

    /// <summary>在后台逐页绘制为 PostScript 指令，所有页面成功后按单一作业提交给支持该格式的 CUPS 队列。</summary>
    /// <param name="layout">已按打印用途筛选的分页布局。</param>
    /// <param name="name">打印队列中显示的作业名称。</param>
    /// <param name="options">目标打印机和份数。</param>
    /// <param name="cancellationToken">绘制期间与启动客户端之前允许取消。</param>
    /// <returns>一次提交的回执，失败时不自动重试或回退。</returns>
    internal Task<PrintResult> PrintLayoutAsync(ReportLayoutDocument layout, string name, PrintOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(layout);
        QueuePrintOptions.Validate(options);
        if (layout.Pages.Count == 0) throw new PrintException("报表没有可打印的页面。");
        var target = new PrintOptions { PrinterName = options.PrinterName, Copies = options.Copies };
        return SubmitTemporaryAsync(".ps", name, target,
            (file, token) => Task.Run(() => CupsPostScriptSurface.Write(file, layout, token), token), cancellationToken);
    }

    /// <summary>接收本地代理已验证大小和格式的 PDF 流。完整写入后才启动 lp，避免截断的输入也被提交。</summary>
    /// <param name="pdf">从当前位置读到末尾，流仍由调用方持有。</param>
    /// <param name="printerName">代理已枚举匹配的队列，不能回退到默认设备。</param>
    /// <param name="copies">经本地代理校验的打印份数。</param>
    /// <param name="cancellationToken">临时文件写入和启动前可取消。</param>
    /// <returns>队列提交结果，失败或超时不自动重试。</returns>
    internal Task<PrintResult> SubmitAsync(Stream pdf, string printerName, int copies, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(printerName)) throw new PrintException("本地代理未指定 CUPS 打印队列。");
        var options = new PrintOptions { PrinterName = printerName, Copies = copies };
        QueuePrintOptions.Validate(options);
        return SubmitTemporaryAsync(".pdf", "ArtsReport", options, pdf.CopyToAsync, cancellationToken);
    }

    /// <summary>临时作业仅允许当前用户读写。写完并刷新后再启动 lp，完成或失败均关闭并清理。</summary>
    /// <param name="extension">内部固定的文件扩展名，供 CUPS 识别格式。</param>
    /// <param name="name">作业显示名称。</param>
    /// <param name="options">已校验的队列设置。</param>
    /// <param name="write">写入完整作业，不关闭传入的流。</param>
    /// <param name="cancellationToken">准备作业时的取消令牌。</param>
    /// <returns>提交回执。</returns>
    private async Task<PrintResult> SubmitTemporaryAsync(string extension, string name, PrintOptions options,
        Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        string path = Path.Combine(Path.GetTempPath(), $"ArtsReport-{Guid.NewGuid():N}{extension}");
        var fileOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose,
            Share = FileShare.Read
        };
        if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        try
        {
            await using var file = new FileStream(path, fileOptions);
            await write(file, cancellationToken).ConfigureAwait(false);
            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (file.Length == 0) throw new PrintException("待打印的文件为空，未提交作业。");
            return await SubmitFileAsync(path, options, cancellationToken, name).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new PrintException("无法保存 CUPS 打印临时文件，请检查临时目录权限和磁盘空间。");
        }
    }

    /// <summary>使用独立参数指定目标、份数和文件。未指定队列时遵循 CUPS 的账户默认设置。</summary>
    /// <param name="path">将被转换为绝对路径的单个本地文件。</param>
    /// <param name="options">已校验的打印选项。</param>
    /// <param name="token">提交开始前的取消令牌。</param>
    /// <param name="name">仅通过独立参数传递的作业标题，文件入口沿用固定标题。</param>
    /// <returns>含 CUPS 作业标识的受理结果。</returns>
    private async Task<PrintResult> SubmitFileAsync(string path, PrintOptions options, CancellationToken token, string name = "ArtsReport")
    {
        var command = CupsCommand.Create("lp");
        var arguments = command.ArgumentList;
        string? target = options.PrinterName;
        int copies = options.Copies;
        if (!string.IsNullOrWhiteSpace(target))
        {
            if (target.StartsWith('-') || target.Any(char.IsControl) || target.Any(char.IsWhiteSpace))
                throw new PrintException("CUPS 打印队列名称无效。");
            arguments.Add("-d");
            arguments.Add(target);
        }
        arguments.Add("-n");
        arguments.Add(copies.ToString(CultureInfo.InvariantCulture));
        arguments.Add("-t");
        arguments.Add(string.IsNullOrWhiteSpace(name) || name.StartsWith('-') || name.Any(char.IsControl) ? "ArtsReport" : name);
        arguments.Add("--");
        arguments.Add(Path.GetFullPath(path));
        var result = await ExecuteAsync(command, token).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            string advice = path.EndsWith(".ps", StringComparison.OrdinalIgnoreCase)
                ? "请检查队列是否支持 PostScript、打印服务和权限。"
                : "请检查指定或默认队列、打印服务和权限。";
            throw new PrintException($"CUPS 提交失败（lp 退出码 {result.ExitCode}），{advice}");
        }

        // 默认队列可能在提交前变化，以 lp 的实际作业标识为准，避免预查询后误报目标。
        const string prefix = "request id is ";
        string receipt = result.Output.Trim();
        string id = receipt.StartsWith(prefix, StringComparison.Ordinal) ? receipt[prefix.Length..].Split(' ')[0] : "";
        string destination = string.IsNullOrWhiteSpace(target) ? "默认队列" : target;
        string detail = id.Length is > 0 and <= 256 && !id.Any(char.IsControl) ? $"作业 {id}" : destination;
        return new PrintResult(true, $"已向 CUPS 提交 {copies} 份（{detail}），不代表已出纸。");
    }

    /// <summary>统一处理客户程序缺失、不可执行和提交前取消，避免在代理错误消息中泄露本地路径。</summary>
    /// <param name="command">仅允许后端创建的 CUPS 命令。</param>
    /// <param name="token">执行令牌。</param>
    /// <returns>单次命令结果。</returns>
    private async Task<(int ExitCode, string Output, string Error)> ExecuteAsync(ProcessStartInfo command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { return await _run(command, token).ConfigureAwait(false); }
        catch (Win32Exception error)
        {
            throw new PrintException($"无法启动 CUPS 客户端 {command.FileName}（系统错误 {error.NativeErrorCode}），请检查是否已安装且可执行。");
        }
    }
}

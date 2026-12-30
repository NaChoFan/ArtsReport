using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>将文件作业绑定到实际枚举的 Windows 队列。普通和静默打印只在目标选择上有区别。</summary>
/// <param name="discovery">本机队列查询器，按当前用户的默认标记解析空目标。</param>
/// <param name="submit">只提交一次的工作进程入口，测试时可替换为内存接收器。</param>
internal sealed class WindowsQueuePrintBackend(
    IPrinterDiscovery discovery, Func<Stream, string, int, CancellationToken, Task> submit)
{
    /// <summary>先固定用户选择，再读取同一份 PDF。找不到指定队列时禁止改投默认设备。</summary>
    /// <param name="job">已检查文件存在的 PDF 作业。</param>
    /// <param name="cancellationToken">仅在交给工作进程前接受取消。</param>
    /// <returns>驱动提交返回后的实际目标及份数，不保证出纸。</returns>
    internal async Task<PrintResult> PrintPdfAsync(PrintJob job, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QueuePrintOptions.Validate(job.Options);
        int copies = job.Options.Copies;
        string path = job.FilePath;
        string target = await ResolveQueueAsync(discovery, job.Options.PrinterName, cancellationToken).ConfigureAwait(false);
        await using FileStream input = OpenPdf(path);
        await submit(input, target, copies, cancellationToken).ConfigureAwait(false);
        return new PrintResult(true, $"已向 Windows 打印队列“{target}”提交 {copies} 份，实际出纸请查看设备状态。");
    }

    /// <summary>布局和文件打印共用一次队列查询，只有未指定名称时才读取系统默认标记。</summary>
    /// <param name="discovery">以当前账户枚举设备的查询入口。</param>
    /// <param name="requested">调用方指定或报表保存的队列名，空白表示系统默认。</param>
    /// <param name="cancellationToken">枚举过程中或枚举结束时允许取消。</param>
    /// <returns>系统枚举返回的完整队列名，保留原始大小写。</returns>
    /// <exception cref="PrintException">目标不存在，或未指定名称且系统无默认打印机。</exception>
    internal static async Task<string> ResolveQueueAsync(
        IPrinterDiscovery discovery, string? requested, CancellationToken cancellationToken)
    {
        var printers = await discovery.GetPrintersAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        bool useDefault = string.IsNullOrWhiteSpace(requested);
        string? target = printers.FirstOrDefault(item => useDefault
            ? item.IsDefault
            : string.Equals(item.Name, requested, StringComparison.OrdinalIgnoreCase))?.Name;
        if (string.IsNullOrWhiteSpace(target))
            throw new PrintException(useDefault ? "没有可用的默认打印机，请先设置默认队列。" : "找不到所选打印机，请重新选择队列。");

        return target;
    }

    /// <summary>以只读共享方式打开源文件，防止发送过程中被其他写入方截断。</summary>
    /// <param name="path">准备阶段生成的 PDF 文件路径。</param>
    /// <returns>由本次作业持有到工作进程返回的文件流。</returns>
    private static FileStream OpenPdf(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new PrintException("无法读取待打印的 PDF，请检查文件是否可访问。");
        }
    }
}

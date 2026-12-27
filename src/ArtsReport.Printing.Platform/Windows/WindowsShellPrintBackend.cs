using System.Diagnostics;
using System.Runtime.InteropServices;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>
/// 提供基于 Windows Shell 文件关联的 PDF 打印能力。
/// </summary>
internal sealed class WindowsShellPrintBackend
{
    /// <summary>
    /// 判断当前平台是否支持该后端。
    /// </summary>
    public bool IsSupported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>
    /// 打印 PDF 文件。
    /// </summary>
    /// <param name="job">打印任务。</param>
    /// <param name="printerName">目标打印机名称。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>打印结果。</returns>
    public async Task<PrintResult> PrintPdfAsync(PrintJob job, string printerName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateOptions(job.Options);
        if (!IsSupported)
        {
            throw new PrintException("当前平台暂不支持 Windows Shell 打印。");
        }

        ProcessStartInfo startInfo = CreateStartInfo(job.FilePath, printerName);

        try
        {
            using Process? process = Process.Start(startInfo);

            if (process is null)
            {
                throw new PrintException("无法启动系统 PDF 打印进程。");
            }

            await WaitForInitialExitAsync(process, cancellationToken).ConfigureAwait(false);

            if (process.HasExited && process.ExitCode != 0)
            {
                throw new PrintException($"系统 PDF 打印进程返回错误码：{process.ExitCode}");
            }

            return new PrintResult(true, $"已启动 PDF 打印程序处理任务 {job.Name}，目标打印机 {printerName}；不代表队列接收或实际出纸。");
        }
        catch (InvalidOperationException exception)
        {
            throw new PrintException($"启动系统 PDF 打印失败：{exception.Message}");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new PrintException($"启动系统 PDF 打印失败：{exception.Message}");
        }
    }

    /// <summary>Shell关联协议不能传递这些控制参数；启动外部程序前拒绝，避免静默按驱动默认值误打。</summary>
    internal static void ValidateOptions(PrintOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> unsupported = [];
        if (options.Copies != 1) unsupported.Add(nameof(PrintOptions.Copies));
        if (!string.IsNullOrWhiteSpace(options.PageRange)) unsupported.Add(nameof(PrintOptions.PageRange));
        if (options.Duplex) unsupported.Add(nameof(PrintOptions.Duplex));
        if (!string.IsNullOrWhiteSpace(options.PaperName)) unsupported.Add(nameof(PrintOptions.PaperName));
        if (options.Orientation != PrintOrientation.Auto) unsupported.Add(nameof(PrintOptions.Orientation));
        if (unsupported.Count > 0)
        {
            throw new PrintException($"Windows Shell PDF打印后端不支持以下显式选项：{string.Join(", ", unsupported)}。未启动打印程序，请使用能够落实这些选项的打印后端。");
        }
    }

    private static ProcessStartInfo CreateStartInfo(string filePath, string printerName)
    {
        if (string.Equals(printerName, "System Default", StringComparison.OrdinalIgnoreCase))
        {
            return new ProcessStartInfo
            {
                FileName = filePath,
                Verb = "print",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }

        return new ProcessStartInfo
        {
            FileName = filePath,
            Verb = "printto",
            Arguments = $"\"{printerName}\"",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
    }

    private static async Task WaitForInitialExitAsync(Process process, CancellationToken cancellationToken)
    {
        Task exitTask = process.WaitForExitAsync(cancellationToken);
        Task delayTask = Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);

        await Task.WhenAny(exitTask, delayTask).ConfigureAwait(false);
    }
}

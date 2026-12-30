using System.IO;
using ArtsReport.Printing.Core;

namespace ArtsReport.Desktop.ProductTests.Printing;

/// <summary>代替宿主的打印服务，只验证提交布局并返回拒绝回执，不访问本机队列。</summary>
internal sealed class PreviewPrinterProbe : IPrintService
{
    /// <summary>收到且验证成功的布局作业数，用于核对取消、重复提交和拒绝路径。</summary>
    internal int Calls { get; private set; }

    /// <summary>预览窗口无权自行枚举宿主设备，任何调用都使检查失败。</summary>
    /// <param name="cancellationToken">调用者的取消令牌，本检查不进入实际查询。</param>
    /// <returns>不产生设备清单。</returns>
    /// <exception cref="InvalidOperationException">窗口试图查询测试服务的设备。</exception>
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("预览不应自行查询打印机。");

    /// <summary>确认预览提交准备页且不附带临时文件后模拟宿主拒绝。</summary>
    /// <param name="job">本次窗口确认的打印任务。</param>
    /// <param name="cancellationToken">窗口取消时禁止记为已提交。</param>
    /// <returns>明确拒绝的宿主回执。</returns>
    /// <exception cref="InvalidDataException">没有提供打印布局或仍在传递文件。</exception>
    public Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (job.ContentKind != PrintJobContentKind.Layout || job.Layout is not { Pages.Count: > 0 }
            || !string.IsNullOrEmpty(job.FilePath))
            throw new InvalidDataException("预览应直接提交报表布局，不应生成临时文件。");
        Calls++;
        return Task.FromResult(new PrintResult(false, "模拟拒绝"));
    }
}

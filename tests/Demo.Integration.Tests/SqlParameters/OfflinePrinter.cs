using ArtsReport.Layout;
using ArtsReport.Printing.Core;

namespace Demo.Integration.Tests.SqlParameters;

/// <summary>离线核对报表打印布局，不枚举设备或向系统队列转发。</summary>
internal sealed class OfflinePrinter : IPrintService
{
    /// <summary>按提交顺序保留实际交给打印服务的布局，供测试核对作业数量和页面内容。</summary>
    internal List<ReportLayoutDocument> Layouts { get; } = [];

    /// <summary>无设备的测试环境始终返回空打印机列表。</summary>
    /// <param name="cancellationToken">不执行实际查询，无需等待取消。</param>
    /// <returns>空设备列表。</returns>
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PrinterInfo>>([]);

    /// <summary>检查引擎直接提交了包含页面的报表布局，未生成中间文件。</summary>
    /// <param name="job">引擎生成的布局作业。</param>
    /// <param name="cancellationToken">已取消的作业不计入提交次数。</param>
    /// <returns>只表示测试替身已收到作业的回执。</returns>
    public Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Assert.Equal(PrintJobContentKind.Layout, job.ContentKind);
        Assert.Empty(job.FilePath);
        var layout = Assert.IsType<ReportLayoutDocument>(job.Layout);
        Assert.NotEmpty(layout.Pages);
        Layouts.Add(layout);
        return Task.FromResult(new PrintResult(true, "已离线接收报表布局。"));
    }
}

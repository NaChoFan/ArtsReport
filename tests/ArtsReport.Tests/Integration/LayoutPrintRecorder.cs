using ArtsReport.Layout;
using ArtsReport.Printing.Core;

namespace ArtsReport.Tests.Integration;

/// <summary>捕获宿主接收的报表布局，拒绝文件作业。各测试可以直接验证输出条件、联次、队列及份数。</summary>
/// <param name="rejectAt">要模拟拒绝的提交序号，从 1 开始，默认零表示全部接受。</param>
internal sealed class LayoutPrintRecorder(int rejectAt = 0) : IPrintService
{
    private readonly List<PrintJob> _jobs = [];

    /// <summary>按到达顺序保存的布局作业，包含模拟拒绝的那次提交。</summary>
    internal IReadOnlyList<PrintJob> Jobs => _jobs;

    /// <summary>按从 1 开始的提交序号模拟回执或异常。未指定时沿用构造时配置的拒绝序号。</summary>
    internal Func<int, PrintResult>? OnSubmit { get; init; }

    /// <summary>对只应提交一次的用例，同时校验调用次数和实际作业内容。</summary>
    internal PrintJob SingleJob => Assert.Single(_jobs);

    /// <summary>取唯一作业中已求值的普通文本，排除预览专用对象和未输出的数据。</summary>
    internal string Text => string.Join("\n", SingleJob.Layout!.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(component => component.Content).OfType<TextLayoutContent>()
        .Select(content => content.Text));

    /// <inheritdoc />
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("离线测试禁止访问打印设备。");

    /// <summary>检查报表只提交已准备的页面，不传递临时文件，并按用例指定的序号返回拒绝结果。</summary>
    /// <param name="job">待验证的布局作业。</param>
    /// <param name="cancellationToken">请求取消后不计入提交次数。</param>
    /// <returns>离线测试回执，不连接打印机。</returns>
    public Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Assert.Equal(PrintJobContentKind.Layout, job.ContentKind);
        Assert.Empty(job.FilePath);
        Assert.NotEmpty(Assert.IsType<ReportLayoutDocument>(job.Layout).Pages);
        _jobs.Add(job);
        if (OnSubmit is not null) return Task.FromResult(OnSubmit(_jobs.Count));
        bool accepted = _jobs.Count != rejectAt;
        return Task.FromResult(new PrintResult(accepted, accepted ? "已离线接收打印布局" : "测试后端拒绝"));
    }
}

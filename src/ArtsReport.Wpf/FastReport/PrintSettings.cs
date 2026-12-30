using FastReport.Printing;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ProductReport = ArtsReport.Wpf.Report;

namespace FastReport;

/// <summary>单份报表的打印选项。创建设置、准备和导出均不会访问设备。</summary>
public sealed class PrintSettings
{
    /// <summary>本次 Windows 打印队列名。留空依次使用报表和系统默认队列，指定的队列不存在时禁止回退。</summary>
    public string? Printer { get; set; }

    /// <summary>一次作业的份数，默认一份。提交时拒绝非正数或驱动无法落实的份数。</summary>
    public int Copies { get; set; } = 1;

    /// <summary>是否先显示 Windows 打印对话框供用户确认。直接打印时由调用方显式关闭。</summary>
    public bool ShowDialog { get; set; } = true;

    /// <summary>本实例的队列边界。测试可替换为离线接收器，空回执只表示用户取消。</summary>
    internal Func<PrintOptions, bool, PreparedPaginator, string, PrintResult?> Submit { get; set; } = WindowsPrintQueue.Submit;

    /// <summary>在当前 STA 线程打印已经准备的页面，不重查数据，也不启动外部 PDF 阅读器。</summary>
    /// <param name="report">当前预览或同步入口持有的产品报表。</param>
    /// <returns>系统提交完成返回真，用户取消返回假。</returns>
    /// <exception cref="PrintException">缺少打印页、参数无效或后端明确拒绝。系统和驱动异常原样传递。</exception>
    internal Task<bool> PrintAsync(ProductReport report) => PrintAsync(report, report.PreparedPages);

    /// <summary>从预览当前显示的独立布局提交一次作业。断打失败或无页时禁止退回整单。</summary>
    /// <param name="report">提供作业标题的产品实例。</param>
    /// <param name="layout">本次确认的布局，允许与原始整单准备页不同。</param>
    /// <param name="token">窗口关闭或宿主取消时，在写入驱动之前拒绝提交。</param>
    /// <returns>提交成功返回真，用户取消返回假。</returns>
    /// <exception cref="PrintException">线程、份数、布局或打印回执无效。</exception>
    /// <exception cref="InvalidOperationException">选机之前或确认期间准备批次已变更。</exception>
    /// <exception cref="OperationCanceledException">当前窗口已取消打印。</exception>
    internal Task<bool> PrintAsync(ProductReport report, ReportLayoutDocument? layout, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new PrintException("请在 WPF 的 STA 线程提交打印。");
        if (Copies <= 0) throw new PrintException("打印份数必须大于零。");
        if (layout is not { Pages.Count: > 0 })
            throw new PrintException("报表没有可打印的准备页。");

        // 打印对话框会进入嵌套消息循环，先固定本次提交参数和页面来源。
        var info = report.GetPreviewInfo(layout);
        var options = ProductReport.ResolvePrintOptions(new PrintOptions { PrinterName = Printer, Copies = Copies }, info);
        bool prompt = ShowDialog;
        string? name = info.Name;
        var pages = new PreparedPaginator(layout, () =>
        {
            token.ThrowIfCancellationRequested();
            report.GetPreviewInfo(layout);
        });
        var result = Submit(options, prompt, pages, string.IsNullOrWhiteSpace(name) ? "报表" : name);
        if (result is null && !prompt) throw new PrintException("直接打印未收到提交回执。");
        if (result is { Success: false }) throw new PrintException($"打印提交失败，{result.Message}");
        return Task.FromResult(result is not null);
    }
}

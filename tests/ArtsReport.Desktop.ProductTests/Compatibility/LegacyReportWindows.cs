using System.IO;
using System.Windows.Threading;
using ArtsReport.Integration;
using ArtsReport.Layout;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>以异步回调替代可见窗口，验证同步调用能等待 Dispatcher 继续执行并接收原始错误。</summary>
internal sealed class LegacyReportWindows : IPreparedReportWindowService
{
    /// <summary>上次预览窗口取得的实际文字，按物理页和布局顺序保存。</summary>
    internal string[] Texts { get; private set; } = [];

    /// <summary>新建设计窗口实际读到的保存目标，仅验证接入，不自动写文件。</summary>
    internal string? Target { get; private set; }

    /// <summary>本适配器仅接收准备结果，不重复读取宿主数据。</summary>
    /// <param name="report">待预览的产品报表。</param>
    /// <param name="cancellationToken">预览取消令牌。</param>
    /// <returns>错误调用直接失败。</returns>
    public Task ShowAsync(Report report, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("预览应直接使用已准备结果。");

    /// <summary>用必须调度回 UI 线程的操作复现异步窗口完成时机。</summary>
    /// <param name="report">旧入口持有的产品报表。</param>
    /// <param name="layout">已经准备的物理页。</param>
    /// <param name="cancellationToken">预览取消令牌。</param>
    /// <returns>实际读取文字后完成的任务。</returns>
    public async Task ShowPreparedAsync(Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (!ReferenceEquals(report.PreparedPages, layout)) throw new InvalidOperationException("窗口接收了其他批次。");
        Texts = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => component.Content).OfType<TextLayoutContent>().Select(item => item.Text).ToArray();
    }

    /// <summary>读取真实设计器输入，检查新建时能够拖入列，且宿主行不混入模板。</summary>
    /// <param name="report">新建并已绑定的产品报表。</param>
    /// <param name="cancellationToken">初始化取消令牌。</param>
    /// <returns>模拟关闭并放弃修改的任务。</returns>
    public async Task DesignAsync(Report report, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        var input = await report.GetDesignerInputAsync(cancellationToken);
        if (report.Document.Pages.Count != 1 || report.Document.DataSources.Single().ReferenceName != "ds.Items"
            || !input.TemplateContent.Contains("Product", StringComparison.Ordinal)
            || input.TemplateContent.Contains("SAMPLE_ROW", StringComparison.Ordinal) || File.Exists(report.FileName))
            throw new InvalidOperationException("新设计丢失注册架构、泄漏业务值或提前写入文件。");
        Target = report.FileName;
    }
}

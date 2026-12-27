using System.Runtime.CompilerServices;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;

namespace ArtsReport.Integration;

public partial class Report
{
    // 多个业务窗口可以独立断打。关闭窗口后不持有派生页面或历史整单。
    private readonly ConditionalWeakTable<ReportLayoutDocument, WeakReference<ReportLayoutDocument>> _continuationOrigins = new();

    /// <summary>宿主是否显式提供了打印服务。默认占位后端不作为可用设备。</summary>
    internal bool HasPreviewPrinter { get; }

    /// <summary>同时核对窗口页和准备批次，防止文件选择或打印确认期间切换报表。</summary>
    private FpxReportInfo GetPreviewInfo(ReportLayoutDocument layout)
    {
        var (full, info) = GetPreparedSnapshot();
        if (!ReferenceEquals(full, layout)
            && (!_continuationOrigins.TryGetValue(layout, out var origin)
                || !origin.TryGetTarget(out var original) || !ReferenceEquals(original, full)))
            throw new InvalidOperationException("报表已更新，请刷新预览并核对内容后重试。");
        if (layout.Pages.Count == 0) throw new InvalidOperationException("当前预览没有可输出的页面。");
        return info;
    }

    /// <summary>在用户确认后将当前窗口的完整布局提交给宿主，不再取数或重新准备。</summary>
    internal Task<PrintResult> PrintPreviewAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!HasPreviewPrinter) throw new InvalidOperationException("宿主未启用打印服务。");
        var info = GetPreviewInfo(layout);
        return Task.Run(() => PrintLayoutAsync(layout, info, null, token), token);
    }

    /// <summary>在界面线程捕获当前页集和格式设置，后台渲染完成后一次提交文件。</summary>
    internal Task ExportPreviewAsync(ReportLayoutDocument layout, RenderFormat format, object? options, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var context = CreateRenderContext(layout, format, GetPreviewInfo(layout), options);
        return Task.Run(async () =>
        {
            var result = await RenderLayoutAsync(context, token).ConfigureAwait(false);
            await WriteFileAtomicallyAsync(path, result.Content, token).ConfigureAwait(false);
        }, token);
    }
}

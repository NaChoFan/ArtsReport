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

    /// <summary>宿主是否显式提供了打印服务。未注入时，桌面窗口必须先由用户明确选机确认。</summary>
    internal bool HasPreviewPrinter { get; }

    /// <summary>同时核对窗口页和准备批次，防止文件选择或打印确认期间切换报表。</summary>
    /// <param name="layout">整单或从当前整单派生的断打布局。</param>
    /// <returns>与当前整单同时冻结的报表信息。</returns>
    /// <exception cref="InvalidOperationException">报表未准备、布局已过期或没有可输出的页面。</exception>
    internal FpxReportInfo GetPreviewInfo(ReportLayoutDocument layout)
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
        return SubmitPreviewAsync(layout, null, token);
    }

    /// <summary>按当前准备批次确认整单或断打。已注入打印服务仅走宿主确认，默认产品窗口必须返回用户选定的具体队列。</summary>
    /// <param name="layout">窗口中已经核对的布局，确认后再次校验所属批次。</param>
    /// <param name="confirmHost">显示打印范围和准备时指定的目标，不枚举宿主设备。</param>
    /// <param name="selectPrinter">在用户点击打印后选机并确认份数。返回空表示拒绝提交。</param>
    /// <param name="token">关窗或刷新时取消，已发送的作业不能保证撤回。</param>
    /// <returns>完整的平台回执，用户取消时返回空。</returns>
    internal async Task<PrintResult?> ConfirmPreviewPrintAsync(ReportLayoutDocument layout,
        Func<string, Task<bool>> confirmHost, Func<string, string?, CancellationToken, Task<PrintOptions?>> selectPrinter,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string? preferred = GetPreviewInfo(layout).DefaultPrinterName;
        string range = _continuationOrigins.TryGetValue(layout, out _) ? "断打新增记录" : "整单";
        string scope = $"{range}，共 {layout.Pages.Count} 页";
        if (HasPreviewPrinter)
        {
            string target = string.IsNullOrWhiteSpace(preferred) ? "由宿主打印服务指定" : preferred;
            if (!await confirmHost($"确认通过宿主打印服务提交{scope}，1 份？\n打印机：{target}").ConfigureAwait(false)) return null;
            return await PrintPreviewAsync(layout, token).ConfigureAwait(false);
        }

        // 只有这条路径可以调用系统选机界面。取消、无设备、队列失效均不能静默转交默认队列。
        var selected = await selectPrinter(scope, preferred, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (selected is null) return null;
        if (string.IsNullOrWhiteSpace(selected.PrinterName) || selected.Copies is < 1 or > 99)
            throw new InvalidOperationException("请明确选择打印机，打印份数须在 1 至 99 之间。");
        var options = new PrintOptions { PrinterName = selected.PrinterName, Copies = selected.Copies };
        return await SubmitPreviewAsync(layout, options, token).ConfigureAwait(false);
    }

    /// <summary>确认后重新匹配当前快照，再将这一份完整布局交给统一提交入口，不重新取数和排版。</summary>
    /// <param name="layout">用户最终确认的预览布局。</param>
    /// <param name="options">系统选机结果，宿主路径留空以应用其原有策略。</param>
    /// <param name="token">后台提交前复查的窗口令牌。</param>
    /// <returns>后端实际接收的作业回执。</returns>
    private Task<PrintResult> SubmitPreviewAsync(ReportLayoutDocument layout, PrintOptions? options, CancellationToken token)
    {
        var info = GetPreviewInfo(layout);
        return Task.Run(() => PrintLayoutAsync(layout, info, options, token), token);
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

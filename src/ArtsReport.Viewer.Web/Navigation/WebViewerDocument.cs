using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Viewer.Web.Navigation;

/// <summary>一次已准备的屏幕预览。回退时复用排版结果，不重新取数或对报表表达式求值。</summary>
/// <param name="Report">用于填充工具栏的实际模板或明细单页视图。</param>
/// <param name="Layout">已按当时的运行参数分页的布局。</param>
/// <param name="Options">宿主为本次预览独立提供的显示与运行选项。</param>
internal sealed record WebViewerDocument(ReportDocument Report, ReportLayoutDocument Layout, WebReportPreviewOptions Options)
{
    /// <summary>本次成功排版的断打范围，供工具栏回显。整单预览为空，不在宿主选项或模板中保存。</summary>
    internal PrintContinuation? Continuation { get; init; }
}

using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering.Navigation;
using SkiaSharp;

namespace ArtsReport.Export.Pdf.Navigation;

/// <summary>把当前文档已求值的组件链接写成原生 PDF 注释，用独立目标名隔离任意业务书签文字。</summary>
internal sealed class PdfHyperlinkAnnotations
{
    private readonly HashSet<int> _pageTargets = [];
    private readonly Dictionary<string, string> _bookmarkNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingBookmarks = new(StringComparer.Ordinal);
    private SKRect _pageBounds;

    /// <summary>在正式绘制前索引全部可达目标，支持从首页跳往末页的链接，不再次求值或读取业务数据。</summary>
    /// <param name="layout">按最终物理页序排列的完整文档。</param>
    /// <param name="cancellationToken">取消本次索引及后续导出的令牌。</param>
    /// <returns>仅由本次 PDF 绘制会话持有的注释索引。</returns>
    /// <exception cref="OperationCanceledException">调用方在索引期间取消导出。</exception>
    internal static PdfHyperlinkAnnotations Create(ReportLayoutDocument layout, CancellationToken cancellationToken)
    {
        var links = new PdfHyperlinkAnnotations();
        foreach (ReportLayoutPage page in layout.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (LayoutBand band in page.Bands)
                links.Index(band.Components, layout.Pages.Count, cancellationToken);
        }

        return links;
    }

    /// <summary>按绘制顺序索引书签及被引用的页码，跳过不可见子树。PDF 名称只使用本地生成的 ASCII 编号。</summary>
    /// <param name="components">当前报表带、容器或子报表的直接子组件。</param>
    /// <param name="pageCount">用于拒绝越界页码的物理总页数。</param>
    /// <param name="cancellationToken">允许在大型明细带内中断索引。</param>
    /// <exception cref="OperationCanceledException">调用方取消导出。</exception>
    private void Index(List<LayoutComponent> components, int pageCount, CancellationToken cancellationToken)
    {
        foreach (LayoutComponent component in components)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!component.IsVisible) continue;

            if (!string.IsNullOrWhiteSpace(component.Bookmark))
                _bookmarkNames.TryAdd(component.Bookmark.Trim(), FormattableString.Invariant($"ArtsBookmark{_bookmarkNames.Count + 1}"));

            string? value = component.HyperlinkValue?.Trim();
            if (component.HyperlinkKind == ReportHyperlinkKind.Bookmark && !string.IsNullOrEmpty(value))
                _pendingBookmarks.Add(value);
            if (component.HyperlinkKind == ReportHyperlinkKind.PageNumber && TryGetPage(value, out int page) && page <= pageCount)
                _pageTargets.Add(page);

            if (component.Content is ContainerLayoutContent container)
                Index(container.Components, pageCount, cancellationToken);
            else if (component.Content is SubreportLayoutContent subreport)
                Index(subreport.ExpandedComponents, pageCount, cancellationToken);
        }
    }

    /// <summary>记录本页点击区域的裁剪边界，只为存在有效页码引用的页面定义页首目标。</summary>
    /// <param name="canvas">已经开始绘制当前物理页的 PDF 画布。</param>
    /// <param name="pageNumber">从一开始的物理页序，不随分组重置。</param>
    /// <param name="bounds">左上角为原点的页面区域，单位为磅。</param>
    internal void BeginPage(SKCanvas canvas, int pageNumber, SKRect bounds)
    {
        _pageBounds = bounds;
        if (_pageTargets.Contains(pageNumber))
            canvas.DrawNamedDestinationAnnotation(SKPoint.Empty, PageName(pageNumber)).Dispose();
    }

    /// <summary>在组件的实际绘制坐标登记书签和链接，允许同一组件同时作为入口和目标。</summary>
    /// <param name="canvas">当前物理页画布，由 Skia 统一转换 PDF 的纵轴方向。</param>
    /// <param name="component">通过可见性和导出资格检查的布局组件。</param>
    /// <param name="bounds">包含父级偏移的绝对坐标，单位为磅。</param>
    internal void Draw(SKCanvas canvas, LayoutComponent component, SKRect bounds)
    {
        // 重复表头等位置可能重用同一书签，首次出现时登记，后续组件不覆盖目标。
        if (component.Bookmark?.Trim() is { Length: > 0 } bookmark && _pendingBookmarks.Remove(bookmark))
        {
            var point = new SKPoint(Math.Clamp(bounds.Left, 0, _pageBounds.Right), Math.Clamp(bounds.Top, 0, _pageBounds.Bottom));
            canvas.DrawNamedDestinationAnnotation(point, _bookmarkNames[bookmark]).Dispose();
        }

        if (component.HyperlinkKind == ReportHyperlinkKind.None || string.IsNullOrWhiteSpace(component.HyperlinkValue)) return;
        if (!float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0) return;
        SKRect area = SKRect.Intersect(bounds, _pageBounds);
        if (area.Width <= 0 || area.Height <= 0) return;

        string value = component.HyperlinkValue.Trim();
        // 仅写入可由 PDF 阅读器直接处理的目标，不把明细报表路径或脚本解释成外部操作。
        using SKData? annotation = component.HyperlinkKind switch
        {
            ReportHyperlinkKind.PageNumber when TryGetPage(value, out int page) && _pageTargets.Contains(page)
                => canvas.DrawLinkDestinationAnnotation(area, PageName(page)),
            ReportHyperlinkKind.Bookmark when _bookmarkNames.TryGetValue(value, out string? name)
                => canvas.DrawLinkDestinationAnnotation(area, name),
            ReportHyperlinkKind.Url when ReportLinkTarget.ResolveUrl(component.HyperlinkValue) is { } url
                => canvas.DrawUrlAnnotation(area, url),
            _ => null,
        };
    }

    /// <summary>使用固定格式解释求值后的物理页码，拒绝小数、零和负数。</summary>
    /// <param name="value">可能为空的组件跳转值。</param>
    /// <param name="page">成功时为从一开始的页码，调用方另行校验总页数。</param>
    /// <returns>输入是否为有效正整数。</returns>
    private static bool TryGetPage(string? value, out int page) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out page) && page > 0;

    /// <summary>为页码跳转建立与业务书签编号不相冲突的 PDF 名称。</summary>
    /// <param name="page">已确认位于文档范围内的物理页序。</param>
    /// <returns>不受本地数字格式影响的目标名称。</returns>
    private static string PageName(int page) => FormattableString.Invariant($"ArtsPage{page}");
}

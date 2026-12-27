using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastReport.Export.Image;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;

namespace FastReport.Printing;

/// <summary>将固定的报表物理页按需交给 WPF，避免在 x86 进程预先解码整份 300 DPI 文档。</summary>
internal sealed class PreparedPaginator(ReportLayoutDocument layout) : DocumentPaginator
{
    /// <summary>报表已经完成分页，WPF 无需再次计算页数。</summary>
    public override bool IsPageCountValid => true;

    /// <summary>实际物理页数，保留空白页及重置逻辑页码的页面。</summary>
    public override int PageCount => layout.Pages.Count;

    /// <summary>打印文档由准备结果提供，无可重新排版的流文档。</summary>
    public override IDocumentPaginatorSource? Source => null;

    /// <summary>首页的设备无关尺寸。分页已经固定，忽略打印系统的重新排版请求。</summary>
    public override Size PageSize { get => PaperSize(layout.Pages[0]); set { } }

    /// <summary>按打印条件单独绘制目标页，并以毫米换算的物理尺寸放置图像。</summary>
    /// <param name="pageNumber">从零开始的物理页索引。</param>
    /// <returns>WPF 的可打印页面，越界时返回缺页标志。</returns>
    public override DocumentPage GetPage(int pageNumber)
    {
        if ((uint)pageNumber >= (uint)PageCount) return DocumentPage.Missing;
        var page = layout.Pages[pageNumber];
        // 内置 Skia 光栅导出器同步编码并返回已完成任务，不等待任何 Dispatcher 回调。
        byte[] bytes = ImageExport.RenderPageAsync(page, new() { Resolution = 300 }, RenderPurpose.Print)
            .GetAwaiter().GetResult().Content;
        using var stream = new MemoryStream(bytes, writable: false);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze();
        var bounds = new Rect(PaperSize(page));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) drawing.DrawImage(image, bounds);
        return new DocumentPage(visual, bounds.Size, bounds, bounds);
    }

    /// <summary>将毫米换算为 WPF 的 1/96 英寸单位，与图像采样密度无关。</summary>
    /// <param name="page">布局输出的单页。</param>
    /// <returns>纸张物理宽高，不缩放到默认打印机页面。</returns>
    private static Size PaperSize(ReportLayoutPage page) =>
        new(LayoutUnitConverter.MillimetersToPixels(page.Width), LayoutUnitConverter.MillimetersToPixels(page.Height));
}

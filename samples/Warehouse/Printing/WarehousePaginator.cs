using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace Demo.Warehouse.Printing;

/// <summary>将 ArtsReport 的打印页转换为 WPF 队列接受的固定分页文档。只保留压缩后的纸面，按需解码。</summary>
internal sealed class WarehousePaginator : DocumentPaginator
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private readonly List<(Size Size, byte[] Png)> _pages = [];

    /// <summary>仅由渲染方法创建，避免将尚无物理页的实例交给队列。</summary>
    private WarehousePaginator() { }

    /// <summary>报表已经完成分页，不允许驱动重新划分明细和签字栏。</summary>
    public override bool IsPageCountValid => true;

    /// <summary>单份单据的物理页数。份数由打印票据控制。</summary>
    public override int PageCount => _pages.Count;

    /// <summary>固定纸面没有可供编辑或重新排版的 WPF 流文档。</summary>
    public override IDocumentPaginatorSource? Source => null;

    /// <summary>首页纸张宽高，单位为 1/96 英寸。打印系统对建议尺寸的修改不改变原始版式。</summary>
    public override Size PageSize { get => _pages[0].Size; set { } }

    /// <summary>演练和实际打印共用同一条渲染路径。先完成全部页面，以免中途发现模板错误时已经送出半张单据。</summary>
    /// <param name="layout">用当前单号准备的完整分页快照。</param>
    /// <returns>在内存中生成的 300 DPI 单据，无临时文件或打印设备访问。</returns>
    /// <exception cref="InvalidOperationException">没有可打印页面或返回了非 PNG 数据。</exception>
    internal static async Task<WarehousePaginator> RenderAsync(ReportLayoutDocument layout)
    {
        if (layout.Pages.Count == 0)
            throw new InvalidOperationException("单据没有可打印页面，请检查单号和模板。");

        var document = new WarehousePaginator();
        var exporter = new PngReportExporter();
        foreach (var page in layout.Pages)
        {
            // Print 会遵循模板的可打印条件。每次只绘制一张纸，避免把显示器上的跨页间隔打到纸面上。
            var output = await exporter.RenderAsync(new RenderContext
            {
                Format = RenderFormat.Png,
                Purpose = RenderPurpose.Print,
                FormatOptions = new PngPageOptions { Resolution = 300 },
                LayoutDocument = new ReportLayoutDocument { Pages = [page] }
            }).ConfigureAwait(false);
            if (!output.Content.AsSpan().StartsWith(PngSignature))
                throw new InvalidOperationException("打印页渲染失败，未生成有效 PNG 图像。");

            var size = new Size(LayoutUnitConverter.MillimetersToPixels(page.Width),
                LayoutUnitConverter.MillimetersToPixels(page.Height));
            document._pages.Add((size, output.Content));
        }

        return document;
    }

    /// <summary>在 WPF 请求指定页时解码纸面，并按原始毫米尺寸而非位图像素数绘制。</summary>
    /// <param name="pageNumber">从零开始的物理页序号。</param>
    /// <returns>指定的打印页，页码越界时返回缺页标记。</returns>
    public override DocumentPage GetPage(int pageNumber)
    {
        if ((uint)pageNumber >= (uint)PageCount) return DocumentPage.Missing;
        var (size, png) = _pages[pageNumber];
        using var stream = new MemoryStream(png, writable: false);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze();
        var bounds = new Rect(size);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) drawing.DrawImage(image, bounds);
        return new DocumentPage(visual, size, bounds, bounds);
    }
}

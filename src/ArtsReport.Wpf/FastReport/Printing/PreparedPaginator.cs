using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;

namespace FastReport.Printing;

/// <summary>按打印队列请求的物理页，从准备布局生成带矢量图形的 WPF 页面。</summary>
/// <param name="layout">已完成分页的报表快照，打印筛选不会修改预览内容。</param>
/// <param name="verifySubmission">写入队列前检查窗口取消状态和整单批次，不在逐页绘制期间中断已提交的作业。</param>
internal sealed class PreparedPaginator(ReportLayoutDocument layout, Action verifySubmission) : DocumentPaginator
{
    /// <summary>在用户完成选机、驱动接受作业前最后核对一次本次打印是否仍然有效。</summary>
    internal void VerifySubmission() => verifySubmission();

    /// <summary>报表已经完成分页，WPF 无需再次计算页数。</summary>
    public override bool IsPageCountValid => true;

    /// <summary>实际物理页数，保留空白页及重置逻辑页码的页面。</summary>
    public override int PageCount => layout.Pages.Count;

    /// <summary>打印文档由准备结果提供，无可重新排版的流文档。</summary>
    public override IDocumentPaginatorSource? Source => null;

    /// <summary>首页的设备无关尺寸。分页已经固定，忽略打印系统的重新排版请求。</summary>
    public override Size PageSize { get => PaperSize(layout.Pages[0]); set { } }

    /// <summary>只筛选并绘制请求的页面，让 XPS 写入器直接取得图形、字形轮廓和原始图片。</summary>
    /// <param name="pageNumber">从零开始的物理页索引。</param>
    /// <returns>WPF 的可打印页面，越界时返回缺页标志。</returns>
    public override DocumentPage GetPage(int pageNumber)
    {
        if ((uint)pageNumber >= (uint)PageCount) return DocumentPage.Missing;
        var source = new ReportLayoutDocument { Pages = [layout.Pages[pageNumber]] };
        var page = source.ForOutput(RenderPurpose.Print).Pages[0];
        var bounds = new Rect(PaperSize(page));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            // 打印绘图使用物理磅，WPF 固定使用 1/96 英寸，缩放只发生在页面根节点。
            double factor = ReportUnitConverter.PointsToPixels(1);
            var units = new ScaleTransform(factor, factor);
            units.Freeze();
            drawing.PushTransform(units);
            LayoutPagePainter.Draw(new WpfPrintSurface(drawing), page, CancellationToken.None);
            drawing.Pop();
        }
        return new DocumentPage(visual, bounds.Size, bounds, bounds);
    }

    /// <summary>将毫米换算为 WPF 的 1/96 英寸单位，与图像采样密度无关。</summary>
    /// <param name="page">布局输出的单页。</param>
    /// <returns>纸张物理宽高，不缩放到默认打印机页面。</returns>
    private static Size PaperSize(ReportLayoutPage page) =>
        new(LayoutUnitConverter.MillimetersToPixels(page.Width), LayoutUnitConverter.MillimetersToPixels(page.Height));
}

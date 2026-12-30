using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf.Navigation;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Pdf;

/// <summary>
/// 使用 SkiaSharp 将统一布局绘制为矢量 PDF，支持 Unicode 字体、颜色、对齐和真实图片。
/// </summary>
internal sealed class SkiaPdfWriter : LayoutPagePainter
{
    private SkiaPdfWriter(PdfFontSession? fonts, PdfHyperlinkAnnotations? links = null)
        : base(fonts, links is null ? null : links.Draw) { }

    /// <summary>将布局文档写入 PDF 字节数组。</summary>
    public static byte[] Write(ReportLayoutDocument layout, RenderContext context, PdfExportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        PdfSigningSession.ValidateOptions(options, layout.Pages.Count);
        PdfFormWriter.ValidateOptions(options, layout.Pages);
        using PdfFontSession? fonts = options.SubsetFonts ? new() : null;
        if (fonts is not null)
        {
            SkiaPdfWriter collector = new(fonts);
            // 对现有布局走同一文字绘制/换行路径收集，不再Prepare或重新调用业务数据源。
            foreach (ReportLayoutPage page in layout.Pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using SKNoDrawCanvas collecting = new(Math.Max(1, checked((int)Math.Ceiling(ToPoint(page.Width)))), Math.Max(1, checked((int)Math.Ceiling(ToPoint(page.Height)))));
                foreach (LayoutComponent component in page.Bands.SelectMany(band => band.Components)) collector.PaintComponent(collecting, component, SKPoint.Empty);
            }
            fonts.Build(cancellationToken);
        }
        using MemoryStream stream = new();
        SKDocumentPdfMetadata metadata = new(Math.Clamp(options.RasterDpi, 72, 1200), Math.Clamp(options.EncodingQuality, 0, 101))
        {
            Title = context.Title,
            Author = context.Author,
            Subject = context.Subject,
            Keywords = context.Keywords,
            Creator = context.Creator,
            Producer = string.IsNullOrWhiteSpace(options.Producer) ? "ArtsReport" : options.Producer,
            Creation = options.Creation,
            Modified = options.Modified,
            PdfA = options.PdfA,
        };
        // 字体收集阶段没有真实 PDF 页面，链接必须等到正式绘制时才写入一次。
        var links = PdfHyperlinkAnnotations.Create(layout, cancellationToken);
        SkiaPdfWriter painter = new(fonts, links);
        using SKDocument document = SKDocument.CreatePdf(stream, metadata);
        for (int pageIndex = 0; pageIndex < layout.Pages.Count; pageIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReportLayoutPage page = layout.Pages[pageIndex];
            float pageWidth = ToPoint(page.Width);
            float pageHeight = ToPoint(page.Height);
            using SKCanvas canvas = document.BeginPage(pageWidth, pageHeight);
            canvas.Clear(SKColors.White);
            SKRect pageBounds = new(0, ToPoint(page.ContinuationTop ?? 0), pageWidth, pageHeight);
            if (page.ContinuationTop.HasValue) canvas.ClipRect(pageBounds);
            links.BeginPage(canvas, pageIndex + 1, pageBounds);
            painter.DrawPage(canvas, page, options.UseLegacyPageFooterLineBounds, cancellationToken);
            document.EndPage();
        }
        document.Close();
        return PdfPostProcessor.Process(stream.ToArray(), layout, options, cancellationToken);
    }
}

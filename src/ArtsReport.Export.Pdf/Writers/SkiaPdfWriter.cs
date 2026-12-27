using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf.Navigation;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using ResolvedTextLine = ArtsReport.Export.Common.SkiaShapedTextLine;

namespace ArtsReport.Export.Pdf;

/// <summary>
/// 使用 SkiaSharp 将统一布局绘制为矢量 PDF，支持 Unicode 字体、颜色、对齐和真实图片。
/// </summary>
internal sealed class SkiaPdfWriter
{
    private const float PointsPerMillimeter = 72f / 25.4f;
    private readonly PdfFontSession? _fonts;
    private PdfHyperlinkAnnotations? _links;
    private SkiaPdfWriter(PdfFontSession? fonts) { _fonts = fonts; }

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
        SkiaPdfWriter painter = new(fonts);
        if (fonts is not null)
        {
            // 对现有布局走同一文字绘制/换行路径收集，不再Prepare或重新调用业务数据源。
            foreach (ReportLayoutPage page in layout.Pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using SKNoDrawCanvas collecting = new(Math.Max(1, checked((int)Math.Ceiling(ToPoint(page.Width)))), Math.Max(1, checked((int)Math.Ceiling(ToPoint(page.Height)))));
                foreach (LayoutComponent component in page.Bands.SelectMany(band => band.Components)) painter.PaintComponent(collecting, component, SKPoint.Empty);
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
        painter._links = PdfHyperlinkAnnotations.Create(layout, cancellationToken);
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
            painter._links.BeginPage(canvas, pageIndex + 1, pageBounds);
            if (page.Watermark is { } backWatermark)
            {
                DrawWatermark(canvas, pageWidth, pageHeight, backWatermark, onTop: false);
            }
            foreach (LayoutBand band in page.Bands)
            {
                bool legacyFooter = options.UseLegacyPageFooterLineBounds && band.Kind == ReportBandKind.PageFooter;
                foreach (LayoutComponent component in band.Components) painter.PaintComponent(canvas, component, SKPoint.Empty, legacyFooter);
            }
            if (page.Watermark is { } frontWatermark)
            {
                DrawWatermark(canvas, pageWidth, pageHeight, frontWatermark, onTop: true);
            }
            document.EndPage();
        }
        document.Close();
        return PdfPostProcessor.Process(stream.ToArray(), layout, options, cancellationToken);
    }

    private static void DrawWatermark(SKCanvas canvas, float pageWidth, float pageHeight, LayoutWatermark watermark, bool onTop)
    {
        if (!string.IsNullOrWhiteSpace(watermark.ImageBase64) && watermark.ShowImageOnTop == onTop)
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(watermark.ImageBase64);
                using SKBitmap? bitmap = SKBitmap.Decode(bytes);
                if (bitmap is not null)
                {
                    byte alpha = (byte)Math.Clamp((int)Math.Round((1.0 - watermark.ImageTransparency) * 255), 0, 255);
                    using SKPaint imagePaint = new() { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true };
                    SKRect dest = ResolveWatermarkImageRect(pageWidth, pageHeight, bitmap.Width, bitmap.Height, watermark.ImageSize);
                    canvas.DrawBitmap(bitmap, dest, imagePaint);
                }
            }
            catch (FormatException)
            {
                // 忽略无法解码的水印图片，不中断整份 PDF 生成。
            }
        }

        if (!string.IsNullOrWhiteSpace(watermark.Text) && watermark.ShowTextOnTop == onTop)
        {
            float angle = watermark.TextRotation switch
            {
                WatermarkTextRotation.Vertical => 90f,
                WatermarkTextRotation.ForwardDiagonal => -45f,
                WatermarkTextRotation.BackwardDiagonal => 45f,
                _ => 0f,
            };
            SKColor color = ParseColor(watermark.TextColor, new SKColor(128, 128, 128, 40));
            using SKTypeface? typeface = SKTypeface.FromFamilyName(watermark.FontFamily, SKFontStyle.Bold) ?? SKTypeface.Default;
            using SKPaint paint = new()
            {
                Color = color,
                Typeface = typeface,
                TextSize = (float)Math.Max(8, watermark.FontSize),
                IsAntialias = true,
            };
            float textWidth = paint.MeasureText(watermark.Text);
            SKFontMetrics metrics = paint.FontMetrics;
            float baselineOffset = -(metrics.Ascent + metrics.Descent) / 2f;

            canvas.Save();
            canvas.Translate(pageWidth / 2f, pageHeight / 2f);
            if (angle != 0f) canvas.RotateDegrees(angle);
            canvas.DrawText(watermark.Text, -textWidth / 2f, baselineOffset, paint);
            canvas.Restore();
        }
    }

    private static SKRect ResolveWatermarkImageRect(float pageWidth, float pageHeight, float imageWidth, float imageHeight, WatermarkImageSize sizeMode)
    {
        if (sizeMode == WatermarkImageSize.Stretch || imageWidth <= 0 || imageHeight <= 0)
        {
            return new SKRect(0, 0, pageWidth, pageHeight);
        }

        if (sizeMode == WatermarkImageSize.Zoom)
        {
            float scale = Math.Min(pageWidth / imageWidth, pageHeight / imageHeight);
            float w = imageWidth * scale;
            float h = imageHeight * scale;
            return new SKRect((pageWidth - w) / 2f, (pageHeight - h) / 2f, (pageWidth + w) / 2f, (pageHeight + h) / 2f);
        }

        return new SKRect((pageWidth - imageWidth) / 2f, (pageHeight - imageHeight) / 2f, (pageWidth + imageWidth) / 2f, (pageHeight + imageHeight) / 2f);
    }

    /// <summary>在给定画布上绘制一个布局对象；PDF页面与像素级回归共用此入口，避免测试复制绘制算法。</summary>
    internal static void DrawComponent(SKCanvas canvas, LayoutComponent component, SKPoint offset)
        => new SkiaPdfWriter(null).PaintComponent(canvas, component, offset);

    private void PaintComponent(SKCanvas canvas, LayoutComponent component, SKPoint offset, bool legacyFooter = false)
    {
        // 输出资格由入口统一处理，绘制时仍须避免隐藏父项留下可点击的子项。
        if (!component.IsVisible) return;
        SKRect bounds = ToRect(component.Bounds, offset);
        _links?.Draw(canvas, component, bounds);
        if (TryParseColor(component.Background, out SKColor background))
        {
            using SKPaint fill = new() { Color = background, Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawRect(bounds, fill);
        }

        switch (component.Content)
        {
            case TextLayoutContent { IsCellular: true } text: DrawCellularText(canvas, bounds, text, component); break;
            case TextLayoutContent text: DrawText(canvas, bounds, text.Text, component, text.HorizontalAlignment, text.VerticalAlignment); break;
            case ZipCodeLayoutContent zipCode: DrawZipCode(canvas, bounds, zipCode, component); break;
            case TableLayoutContent table: DrawTable(canvas, bounds, table, component); break;
            case PictureLayoutContent picture:
                if (_fonts?.IsCollecting != true) DrawPicture(canvas, bounds, picture, component);
                break;
            case BarcodeLayoutContent barcode: DrawBarcode(canvas, bounds, barcode, component); break;
            case ChartLayoutContent chart: DrawChart(canvas, bounds, chart, component); break;
            case SubreportLayoutContent subreport: DrawSubreport(canvas, bounds, subreport, component); break;
            case ShapeLayoutContent shape: DrawShape(canvas, bounds, shape); break;
            case LineLayoutContent line: DrawLine(canvas, bounds, line, legacyFooter && component.GrowToBottom); break;
            case CheckBoxLayoutContent checkBox: DrawCheckBox(canvas, bounds, checkBox, component); break;
            case RichTextLayoutContent richText:
                if (richText.IsRtf && richText.ConvertRichText) DrawRtfText(canvas, bounds, richText, component);
                else DrawText(canvas, bounds, ToPlainText(richText), component);
                break;
            case ContainerLayoutContent container:
                foreach (LayoutComponent child in container.Components)
                    PaintComponent(canvas, child, new SKPoint(bounds.Left, bounds.Top));
                break;
        }
        // 表格外沿也由各单元格拥有；再次叠画组件框会覆盖显式None和边线颜色覆盖。
        if (component.Content is not TableLayoutContent) DrawComponentBorder(canvas, bounds, component);
    }

    /// <summary>使用布局层生成的邮编矢量笔画绘制 PDF，保持缩放后边缘清晰。</summary>
    private static void DrawZipCode(SKCanvas canvas, SKRect bounds, ZipCodeLayoutContent content, LayoutComponent component)
    {
        foreach (ZipCodeLayoutStroke stroke in content.Strokes)
        {
            SKColor color = ParseColor(component.Foreground, SKColors.Black);
            if (stroke.Kind == ZipCodeStrokeKind.Grid) color = color.WithAlpha(96);
            using SKPaint paint = new() { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(.35f, ToPoint(stroke.Width)), StrokeCap = SKStrokeCap.Round, IsAntialias = true };
            canvas.DrawLine(bounds.Left + ToPoint(stroke.X1), bounds.Top + ToPoint(stroke.Y1), bounds.Left + ToPoint(stroke.X2), bounds.Top + ToPoint(stroke.Y2), paint);
        }
    }

    private static void DrawComponentBorder(SKCanvas canvas, SKRect bounds, LayoutComponent component)
    {
        if (component.BorderLines == ReportBorderLines.None) return;
        // 公开布局也可能由宿主手工构造，非有限/超出float的线宽不能传入本机绘图库。
        float width = GetBorderPointWidth(component.BorderWidth);
        using SKPaint paint = new() { Color = ParseColor(component.BorderColor, SKColors.Black), Style = SKPaintStyle.Stroke, StrokeWidth = width, IsAntialias = true };
        if (component.BorderLines.HasFlag(ReportBorderLines.Left)) canvas.DrawLine(bounds.Left, bounds.Top, bounds.Left, bounds.Bottom, paint);
        if (component.BorderLines.HasFlag(ReportBorderLines.Top)) canvas.DrawLine(bounds.Left, bounds.Top, bounds.Right, bounds.Top, paint);
        if (component.BorderLines.HasFlag(ReportBorderLines.Right)) canvas.DrawLine(bounds.Right, bounds.Top, bounds.Right, bounds.Bottom, paint);
        if (component.BorderLines.HasFlag(ReportBorderLines.Bottom)) canvas.DrawLine(bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom, paint);
    }
    private void DrawText(SKCanvas canvas, SKRect bounds, string text, LayoutComponent style, TextHorizontalAlignment horizontal = TextHorizontalAlignment.Left, TextVerticalAlignment vertical = TextVerticalAlignment.Top)
    {
        SKRect outer = bounds;
        if (style.Content is TextLayoutContent { Padding: { } padding })
        {
            var content = ReportPaddingGeometry.ContentBounds(new(bounds.Left, bounds.Top, bounds.Width, bounds.Height), padding, 72 / 25.4);
            bounds = new((float)content.Left, (float)content.Top, (float)content.Right, (float)content.Bottom);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
        }
        float textSize = (float)(style.FontSize ?? 10);
        SKColor color = ParseColor(style.Foreground, SKColors.Black);
        IEnumerable<string> sourceLines = SplitTextLines(text);
        if (style.Content is TextLayoutContent { MeasuredLines: { } measuredLines } prepared && prepared.Text == text)
            sourceLines = measuredLines;
        else if (style.Content is TextLayoutContent { WordWrap: true })
        {
            sourceLines = sourceLines.SelectMany(line => WrapTextElements(line, bounds.Width, candidate =>
            {
                using ResolvedTextLine measured = ResolvedTextLine.Create(candidate, style, textSize, color);
                return measured.Width;
            }));
        }
        if (style.Content is TextLayoutContent { IsCellular: false, Trimming: not TextTrimming.None } trimmed)
            sourceLines = sourceLines.Select(line => TrimTextElements(line, bounds.Width, trimmed.Trimming, candidate =>
            {
                using ResolvedTextLine measured = ResolvedTextLine.Create(candidate, style, textSize, color);
                return measured.Width;
            }));
        List<ResolvedTextLine> lines = ResolvedTextLine.CreateLines(sourceLines, style, textSize, color);
        try
        {
            float blockHeight = lines.Sum(line => GetLineAdvance(style, line.LineHeight));
            float top = vertical switch { TextVerticalAlignment.Center => bounds.MidY - blockHeight / 2, TextVerticalAlignment.Bottom => bounds.Bottom - blockHeight, _ => bounds.Top };
            canvas.Save();
            SKRect clip = style.Content is TextLayoutContent { ClipToObjectBounds: true } ? outer : bounds;
            if (style.Content is TextLayoutContent { IsCellular: false, Angle: 0, WordWrap: false, Trimming: TextTrimming.None }
                && lines.Any(line => line.Width > bounds.Width))
                ClipOverflowingText(canvas, clip, lines.Max(line => line.Width), 0);
            else if (style.Content is TextLayoutContent { UseLegacyFontMetrics: true, IsCellular: false,
                Angle: 0, WordWrap: true, Trimming: TextTrimming.None } && lines.Count > 1 && blockHeight > clip.Height)
                ClipOverflowingText(canvas, clip, 0, blockHeight);
            else canvas.ClipRect(clip);
            if (style.Content is TextLayoutContent { Angle: not 0 } rotated) canvas.RotateDegrees((float)rotated.Angle, bounds.MidX, bounds.MidY);
            foreach (ResolvedTextLine line in lines)
            {
                float x = horizontal switch { TextHorizontalAlignment.Center => bounds.MidX - line.Width / 2, TextHorizontalAlignment.Right => bounds.Right - line.Width, _ => bounds.Left };
                float baseline = top - line.Ascent;
                line.Draw(canvas, x, baseline, _fonts);
                top += GetLineAdvance(style, line.LineHeight);
            }
            canvas.Restore();
        }
        finally { foreach (ResolvedTextLine line in lines) line.Dispose(); }
    }

    /// <summary>让 PDF 保留超宽行及旧宿主折行文字的完整字形序列，同时只显示原裁剪框内的墨迹。</summary>
    /// <param name="canvas">已保存状态的绘制画布，由调用方在绘制文字后恢复。</param>
    /// <param name="clip">最终可见的外框或留白后的内容框，单位为磅。</param>
    /// <param name="lineWidth">最长行的整形宽度，向两侧预留以覆盖左、中、右对齐。</param>
    /// <param name="blockHeight">折行后的文字块高度，向上下预留以覆盖不同垂直对齐方式，单位为磅。</param>
    private static void ClipOverflowingText(SKCanvas canvas, SKRect clip, float lineWidth, float blockHeight)
    {
        // Skia PDF 在写入文字操作符前会按裁剪包围盒剔除整枚字形。
        // 先保留整块文字的包围盒，再减去外侧区域。差集的可见范围仍严格等于 clip，
        // PDF 端用正常的路径裁剪同一行文字，不额外绘制或修改字体、起点及字距。
        SKRect extent = SKRect.Inflate(clip, lineWidth, blockHeight);
        canvas.ClipRect(extent);
        using SKPath overflow = new() { FillType = SKPathFillType.EvenOdd };
        overflow.AddRect(extent);
        overflow.AddRect(clip);
        canvas.ClipPath(overflow, SKClipOperation.Difference);
    }

    /// <summary>普通文本与富文本共享换行规范化，保留独立回车、连续空行和末尾空行。</summary>
    private static string[] SplitTextLines(string text) => MeasuredTextLineBreaker.SplitLines(text);

    /// <summary>普通文本沿用字号倍率；表格明确请求实际行包络时与自动尺寸一致，显式LineHeight仍优先。</summary>
    internal static float GetLineAdvance(LayoutComponent style, float measuredLineHeight)
    {
        if (style.Content is not TextLayoutContent { IsCellular: false } text) return measuredLineHeight;
        if (text.FixedLineHeight <= 0 && text.UseFontMetricsLineHeight && text.LineHeight <= 0) return measuredLineHeight;
        double points = text.FixedLineHeight > 0 ? LayoutUnitConverter.MillimetersToPoints(text.FixedLineHeight)
            : Math.Max(1, style.FontSize ?? 10) * (text.LineHeight > 0 ? text.LineHeight : 1.2);
        if (!double.IsFinite(points) || points > float.MaxValue)
            throw new InvalidOperationException("PDF文本行高超出支持范围。");
        return (float)points;
    }

    /// <summary>按统一布局格阵绘制逐字符文本，保证 PDF 与 HTML 使用相同的单元格数量和间距。</summary>
    private void DrawCellularText(SKCanvas canvas, SKRect bounds, TextLayoutContent content, LayoutComponent component)
    {
        using SKPaint border = new()
        {
            Color = ParseColor(component.BorderColor, SKColors.Black),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = GetBorderPointWidth(component.BorderWidth),
            IsAntialias = true,
        };
        foreach (CellularTextLayoutCell cell in content.Cells)
        {
            SKRect cellBounds = new(
                bounds.Left + ToPoint(cell.Bounds.Left),
                bounds.Top + ToPoint(cell.Bounds.Top),
                bounds.Left + ToPoint(cell.Bounds.Right),
                bounds.Top + ToPoint(cell.Bounds.Bottom));
            canvas.DrawRect(cellBounds, border);
            if (!string.IsNullOrEmpty(cell.Text)) DrawText(canvas, cellBounds, cell.Text, component, TextHorizontalAlignment.Center, TextVerticalAlignment.Center);
        }
    }

    /// <summary>按共享 RTF Run 绘制字符级粗斜体、字号、颜色和下划线，并继续使用 Unicode 字体回退与 HarfBuzz。</summary>
    private void DrawRtfText(SKCanvas canvas, SKRect bounds, RichTextLayoutContent content, LayoutComponent component)
    {
        using var block = SkiaRichTextBlock.Create(content, component, new() { MaximumWidth = bounds.Width, PicturesInParagraph = content.PicturesInParagraph });
        canvas.Save();
        try
        {
            canvas.ClipRect(bounds);
            block.Draw(canvas, bounds.Left, bounds.Top, fonts: _fonts);
        }
        finally { canvas.Restore(); }
    }

    /// <summary>按连续字体族拆分文本，保留代理对组成的 Unicode code point。</summary>
    internal static IReadOnlyList<FontFamilyRun> SegmentFontFamilies(string text, string primaryFamily, Func<Rune, string> resolveFamily)
        => ResolvedTextLine.SegmentFontFamilies(text, primaryFamily, resolveFamily).Select(run => new FontFamilyRun(run.Text, run.FontFamily)).ToArray();

    /// <summary>
    /// 判断文本是否包含需要 HarfBuzz 字形整形或从右向左布局的常见 Unicode 脚本。
    /// 该判断用于诊断和测试；实际 PDF 绘制对所有字体段统一启用 shaping，确保拉丁连字也保持一致。
    /// </summary>
    internal static bool UsesComplexTextShaping(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.EnumerateRunes().Any(rune => rune.Value is >= 0x0590 and <= 0x08FF or >= 0x0900 and <= 0x0DFF or >= 0xFB1D and <= 0xFEFC);
    }
    /// <summary>按 Unicode 文本元素换行，避免拆散代理对、组合附加符和 emoji 序列。</summary>
    internal static IReadOnlyList<string> WrapTextElements(string text, float maximumWidth, Func<string, float> measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        return MeasuredTextLineBreaker.WrapLine(text, maximumWidth, candidate => measure(candidate));
    }
    /// <summary>按完整Unicode文本元素或空白分词边界裁剪水平溢出；实际整形宽度由调用方提供，省略号也参与度量。</summary>
    internal static string TrimTextElements(string text, float maximumWidth, TextTrimming trimming, Func<string, float> measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        return MeasuredTextLineBreaker.TrimLine(text, maximumWidth, trimming, candidate => measure(candidate));
    }

    private void DrawTable(SKCanvas canvas, SKRect bounds, TableLayoutContent table, LayoutComponent style)
    {
        IReadOnlyList<double> resolvedWidths = table.ResolveColumnWidths(bounds.Width);
        float[] columnWidths = resolvedWidths.Select(width => (float)width).ToArray();
        float[] rowTops = new float[table.Rows.Count + 1];
        rowTops[0] = bounds.Top;
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            rowTops[rowIndex + 1] = rowTops[rowIndex] + ToPoint(table.Rows[rowIndex].Height);
        }
        HashSet<(int Row, int Column)> occupied = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            int columnIndex = 0;
            foreach (TableLayoutCell cell in table.Rows[rowIndex].Cells)
            {
                while (occupied.Contains((rowIndex, columnIndex))) columnIndex++;
                int columnSpan = Math.Max(1, cell.ColumnSpan);
                int rowSpan = Math.Max(1, cell.RowSpan);
                int endColumn = Math.Min(columnWidths.Length, columnIndex + columnSpan);
                int endRow = Math.Min(table.Rows.Count, rowIndex + rowSpan);
                float left = bounds.Left + columnWidths.Take(columnIndex).Sum();
                float width = columnWidths.Skip(columnIndex).Take(Math.Max(0, endColumn - columnIndex)).Sum();
                SKRect cellBounds = new(left, rowTops[rowIndex], left + width, rowTops[endRow]);
                LayoutComponent cellStyle = TableCellStyleResolver.Resolve(style, cell);
                if (TryParseColor(cellStyle.Background, out SKColor cellBackground))
                {
                    using SKPaint fill = new() { Color = cellBackground, Style = SKPaintStyle.Fill };
                    canvas.DrawRect(cellBounds, fill);
                }
                // 合并格只绘制外轮廓；三端共用图案/相位及双线角点，不能在此退化为连续单线。
                const double borderScale = 72 / 25.4;
                SkiaTableBorderPainter.Draw(canvas, TableBorderGeometry.Create(
                    new(cellBounds.Left / borderScale, cellBounds.Top / borderScale,
                        cellBounds.Width / borderScale, cellBounds.Height / borderScale), style, cell, borderScale), legacyPixelWidth: .75);
                // DrawText的对齐参数不会自动读取Content；必须传递单格设置，合并格也按完整外轮廓定位。
                DrawText(canvas, cell.Padding is null ? SKRect.Inflate(cellBounds, -2, -1) : cellBounds, cell.Text, cellStyle, cell.HorizontalAlignment, cell.VerticalAlignment);
                for (int rowOffset = 0; rowOffset < rowSpan; rowOffset++)
                {
                    for (int columnOffset = 0; columnOffset < columnSpan; columnOffset++)
                    {
                        occupied.Add((rowIndex + rowOffset, columnIndex + columnOffset));
                    }
                }
                columnIndex += columnSpan;
            }
        }
    }

    private void DrawPicture(SKCanvas canvas, SKRect bounds, PictureLayoutContent picture, LayoutComponent style)
    {
        string effectiveSource = PictureImageProcessor.ApplyTransparentColor(picture.Source, picture.TransparentColor);
        using SKImage? image = LoadImage(effectiveSource);
        if (image is null)
        {
            if (picture.ShowErrorImage) DrawPlaceholder(canvas, bounds, $"▧ {picture.Source}", style);
            return;
        }
        SKRect contentBounds = new(
            Math.Min(bounds.Right, bounds.Left + (float)picture.PaddingLeft),
            Math.Min(bounds.Bottom, bounds.Top + (float)picture.PaddingTop),
            Math.Max(bounds.Left, bounds.Right - (float)picture.PaddingRight),
            Math.Max(bounds.Top, bounds.Bottom - (float)picture.PaddingBottom));
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0) return;
        SKRect destination = picture.SizeMode switch
        {
            PictureSizeMode.Normal => AlignPicture(contentBounds, Math.Min(contentBounds.Width, image.Width), Math.Min(contentBounds.Height, image.Height), picture.ImageAlign),
            PictureSizeMode.Contain => FitPicture(contentBounds, image.Width, image.Height, false, picture.ImageAlign),
            PictureSizeMode.Cover => FitPicture(contentBounds, image.Width, image.Height, true, picture.ImageAlign),
            _ => contentBounds,
        };
        byte alpha = (byte)Math.Round((1 - Math.Clamp(picture.Transparency, 0, 1)) * 255);
        using SKPaint paint = new() { IsAntialias = true, FilterQuality = SKFilterQuality.High, Color = SKColors.White.WithAlpha(alpha) };
        using SKColorFilter? grayscaleFilter = picture.Grayscale ? CreateGrayscaleFilter() : null;
        paint.ColorFilter = grayscaleFilter;
        canvas.Save();
        canvas.ClipRect(contentBounds);
        using SKPath? shapePath = CreatePictureShapePath(contentBounds, picture.Shape);
        if (shapePath is not null) canvas.ClipPath(shapePath, SKClipOperation.Intersect, true);
        canvas.RotateDegrees(picture.Angle, contentBounds.MidX, contentBounds.MidY);
        if (picture.Tile)
        {
            float tileWidth = Math.Max(1, image.Width);
            float tileHeight = Math.Max(1, image.Height);
            for (float top = contentBounds.Top; top < contentBounds.Bottom; top += tileHeight)
                for (float left = contentBounds.Left; left < contentBounds.Right; left += tileWidth)
                    canvas.DrawImage(image, new SKRect(left, top, left + tileWidth, top + tileHeight), paint);
        }
        else canvas.DrawImage(image, destination, paint);
        canvas.Restore();
    }

    /// <summary>计算等比缩放后的九宫格目标矩形，Cover 超出部分由调用方裁剪。</summary>
    private static SKRect FitPicture(SKRect bounds, int width, int height, bool cover, PictureImageAlign alignment)
    {
        float scale = cover ? Math.Max(bounds.Width / width, bounds.Height / height) : Math.Min(bounds.Width / width, bounds.Height / height);
        return AlignPicture(bounds, width * scale, height * scale, alignment);
    }

    /// <summary>按 FastReport 九宫格对齐计算图片目标矩形。</summary>
    private static SKRect AlignPicture(SKRect bounds, float width, float height, PictureImageAlign alignment)
    {
        float left = alignment is PictureImageAlign.Top_Right or PictureImageAlign.Center_Right or PictureImageAlign.Bottom_Right
            ? bounds.Right - width
            : alignment is PictureImageAlign.Top_Center or PictureImageAlign.Center_Center or PictureImageAlign.Bottom_Center
                ? bounds.MidX - width / 2
                : bounds.Left;
        float top = alignment is PictureImageAlign.Bottom_Left or PictureImageAlign.Bottom_Center or PictureImageAlign.Bottom_Right
            ? bounds.Bottom - height
            : alignment is PictureImageAlign.Center_Left or PictureImageAlign.Center_Center or PictureImageAlign.Center_Right
                ? bounds.MidY - height / 2
                : bounds.Top;
        return new SKRect(left, top, left + width, top + height);
    }

    /// <summary>创建图片商业裁剪形状；矩形无需附加路径。</summary>
    private static SKPath? CreatePictureShapePath(SKRect bounds, PictureShape shape)
    {
        if (shape == PictureShape.Rectangle) return null;
        SKPath path = new();
        switch (shape)
        {
            case PictureShape.RoundRectangle:
                path.AddRoundRect(bounds, Math.Min(bounds.Width, bounds.Height) * .1f, Math.Min(bounds.Width, bounds.Height) * .1f);
                break;
            case PictureShape.Ellipse:
                path.AddOval(bounds);
                break;
            case PictureShape.Triangle:
                path.MoveTo(bounds.MidX, bounds.Top); path.LineTo(bounds.Right, bounds.Bottom); path.LineTo(bounds.Left, bounds.Bottom); path.Close();
                break;
            case PictureShape.Diamond:
                path.MoveTo(bounds.MidX, bounds.Top); path.LineTo(bounds.Right, bounds.MidY); path.LineTo(bounds.MidX, bounds.Bottom); path.LineTo(bounds.Left, bounds.MidY); path.Close();
                break;
        }
        return path;
    }

    /// <summary>创建与浏览器 grayscale(1) 一致的亮度灰度矩阵。</summary>
    private static SKColorFilter CreateGrayscaleFilter() => SKColorFilter.CreateColorMatrix([
        .2126f, .7152f, .0722f, 0, 0,
        .2126f, .7152f, .0722f, 0, 0,
        .2126f, .7152f, .0722f, 0, 0,
        0, 0, 0, 1, 0]);

    private void DrawBarcode(SKCanvas canvas, SKRect bounds, BarcodeLayoutContent barcode, LayoutComponent style)
    {
        SKRect? caption = SkiaBarcodePainter.DrawModules(canvas, bounds, barcode, new(ParseColor(style.Foreground, SKColors.Black), 1));
        if (barcode.Modules.Count == 0) { DrawPlaceholder(canvas, bounds, barcode.DiagnosticMessage ?? barcode.Value, style); return; }
        if (caption is not { Width: > 0, Height: > 0 } textBounds) return;
        canvas.Save();
        try { canvas.ClipRect(textBounds); DrawText(canvas, textBounds, barcode.Value, style, TextHorizontalAlignment.Center); }
        finally { canvas.Restore(); }
    }

    private void DrawChart(SKCanvas canvas, SKRect bounds, ChartLayoutContent chart, LayoutComponent style)
    {
        IReadOnlyList<ChartLayoutSeries> series = GetEffectiveChartSeries(chart);
        DrawBorder(canvas, bounds);
        DrawText(canvas, new SKRect(bounds.Left + 2, bounds.Top + 1, bounds.Right - 2, bounds.Top + 16), chart.Title, style, TextHorizontalAlignment.Center);
        if (series.Count == 0) { DrawText(canvas, SKRect.Inflate(bounds, -4, -18), chart.DiagnosticMessage ?? "无图表数据", style); return; }
        SKRect plot = new(bounds.Left + 8, bounds.Top + 20, bounds.Right - 5, bounds.Bottom - 8);
        if (chart.Kind == ChartKind.Pie) { DrawPieChart(canvas, plot, series[0].Points); return; }
        if (chart.Kind == ChartKind.Doughnut)
        {
            DrawPieChart(canvas, plot, series[0].Points);
            float size = Math.Min(plot.Width, plot.Height);
            using SKPaint hole = new() { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawCircle(plot.MidX, plot.MidY, size * 0.24f, hole);
            return;
        }
        if (chart.Kind == ChartKind.Radar) { DrawRadarChart(canvas, plot, series); return; }
        if (chart.Kind == ChartKind.StackedBar) { DrawStackedChartBars(canvas, plot, series); return; }
        if (chart.Kind == ChartKind.HorizontalBar) { DrawHorizontalChartBars(canvas, plot, series); return; }
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        ChartLayoutSeries[] areaSeries = series.Where(item => GetChartSeriesKind(item, chart.Kind) == ChartKind.Area).ToArray();
        ChartLayoutSeries[] lineSeries = series.Where(item => GetChartSeriesKind(item, chart.Kind) == ChartKind.Line).ToArray();
        ChartLayoutSeries[] barSeries = series.Where(item => GetChartSeriesKind(item, chart.Kind) == ChartKind.Bar).ToArray();
        DrawChartAreas(canvas, plot, maximum, areaSeries);
        DrawChartBars(canvas, plot, maximum, barSeries);
        DrawChartLines(canvas, plot, maximum, lineSeries);
    }

    private static void DrawChartAreas(SKCanvas canvas, SKRect plot, double maximum, IReadOnlyList<ChartLayoutSeries> series)
    {
        for (int s = 0; s < series.Count; s++)
        {
            ChartLayoutSeries item = series[s];
            SKColor baseColor = GetChartSeriesColor(item, s);
            using SKPaint fill = new() { Color = baseColor.WithAlpha(72), IsAntialias = true, Style = SKPaintStyle.Fill };
            using SKPaint stroke = new() { Color = baseColor, IsAntialias = true, StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
            using SKPath areaPath = new();
            using SKPath linePath = new();
            for (int i = 0; i < item.Points.Count; i++)
            {
                float x = item.Points.Count == 1 ? plot.MidX : plot.Left + i * plot.Width / (item.Points.Count - 1);
                float y = plot.Bottom - (float)(Math.Abs(item.Points[i].Value) / maximum) * plot.Height;
                if (i == 0) { areaPath.MoveTo(x, plot.Bottom); areaPath.LineTo(x, y); linePath.MoveTo(x, y); }
                else { areaPath.LineTo(x, y); linePath.LineTo(x, y); }
                if (i == item.Points.Count - 1) { areaPath.LineTo(x, plot.Bottom); areaPath.Close(); }
            }
            canvas.DrawPath(areaPath, fill);
            canvas.DrawPath(linePath, stroke);
        }
    }

    private static void DrawStackedChartBars(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        int count = series.Max(item => item.Points.Count);
        double[] totals = new double[count];
        for (int c = 0; c < count; c++) totals[c] = series.Sum(s => c < s.Points.Count ? Math.Abs(s.Points[c].Value) : 0);
        double maximum = Math.Max(1, totals.DefaultIfEmpty(1).Max());
        float categoryWidth = plot.Width / Math.Max(1, count);
        float barWidth = Math.Max(1.5f, categoryWidth - 3);
        float[] baseline = new float[count];
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint paint = new() { Color = GetChartSeriesColor(series[s], s), IsAntialias = true, Style = SKPaintStyle.Fill };
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                float h = (float)(Math.Abs(series[s].Points[c].Value) / maximum) * plot.Height;
                canvas.DrawRect(plot.Left + c * categoryWidth + 1.5f, plot.Bottom - baseline[c] - h, barWidth, h, paint);
                baseline[c] += h;
            }
        }
    }

    private static void DrawHorizontalChartBars(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        int count = series.Max(item => item.Points.Count);
        float categoryHeight = plot.Height / Math.Max(1, count);
        float barHeight = Math.Max(1, (categoryHeight - 2) / series.Count);
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint paint = new() { Color = GetChartSeriesColor(series[s], s), IsAntialias = true, Style = SKPaintStyle.Fill };
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                float w = (float)(Math.Abs(series[s].Points[c].Value) / maximum) * plot.Width;
                canvas.DrawRect(plot.Left, plot.Top + c * categoryHeight + 1 + s * barHeight, w, Math.Max(1, barHeight - .6f), paint);
            }
        }
    }

    private static void DrawRadarChart(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        int axes = Math.Max(3, series.Max(item => item.Points.Count));
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        float radius = Math.Min(plot.Width, plot.Height) * 0.44f;
        using SKPaint grid = new() { Color = SKColor.Parse("#D0D7DE"), Style = SKPaintStyle.Stroke, StrokeWidth = .6f, IsAntialias = true };
        for (int ring = 1; ring <= 3; ring++)
        {
            float r = radius * ring / 3f;
            using SKPath ringPath = new();
            for (int i = 0; i < axes; i++)
            {
                double a = -Math.PI / 2 + 2 * Math.PI * i / axes;
                float x = plot.MidX + (float)(Math.Cos(a) * r), y = plot.MidY + (float)(Math.Sin(a) * r);
                if (i == 0) ringPath.MoveTo(x, y); else ringPath.LineTo(x, y);
            }
            ringPath.Close();
            canvas.DrawPath(ringPath, grid);
        }
        for (int s = 0; s < series.Count; s++)
        {
            SKColor baseColor = GetChartSeriesColor(series[s], s);
            using SKPaint fill = new() { Color = baseColor.WithAlpha(64), Style = SKPaintStyle.Fill, IsAntialias = true };
            using SKPaint stroke = new() { Color = baseColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, IsAntialias = true };
            using SKPath path = new();
            for (int i = 0; i < axes; i++)
            {
                double val = i < series[s].Points.Count ? Math.Abs(series[s].Points[i].Value) : 0;
                float r = (float)(val / maximum) * radius;
                double a = -Math.PI / 2 + 2 * Math.PI * i / axes;
                float x = plot.MidX + (float)(Math.Cos(a) * r), y = plot.MidY + (float)(Math.Sin(a) * r);
                if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
            }
            path.Close();
            canvas.DrawPath(path, fill);
            canvas.DrawPath(path, stroke);
        }
    }

    /// <summary>先绘制组合图中的柱形，使随后绘制的折线和标记保持在柱形上层。</summary>
    private static void DrawChartBars(SKCanvas canvas, SKRect plot, double maximum, IReadOnlyList<ChartLayoutSeries> series)
    {
        if (series.Count == 0) return;
        int categoryCount = series.Max(item => item.Points.Count);
        float categoryWidth = plot.Width / Math.Max(1, categoryCount);
        float barWidth = Math.Max(1, (categoryWidth - 2) / series.Count);
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
        {
            ChartLayoutSeries item = series[seriesIndex];
            using SKPaint paint = new() { Color = GetChartSeriesColor(item, seriesIndex), IsAntialias = true, Style = SKPaintStyle.Fill };
            for (int pointIndex = 0; pointIndex < item.Points.Count; pointIndex++)
            {
                float height = (float)(Math.Abs(item.Points[pointIndex].Value) / maximum) * plot.Height;
                float left = plot.Left + pointIndex * categoryWidth + 1 + seriesIndex * barWidth;
                canvas.DrawRect(left, plot.Bottom - height, Math.Max(1, barWidth - .6f), height, paint);
            }
        }
    }

    /// <summary>在柱形之后绘制组合图折线和标记，避免数据线被柱形遮挡。</summary>
    private static void DrawChartLines(SKCanvas canvas, SKRect plot, double maximum, IReadOnlyList<ChartLayoutSeries> series)
    {
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
        {
            ChartLayoutSeries item = series[seriesIndex];
            using SKPaint paint = new() { Color = GetChartSeriesColor(item, seriesIndex), IsAntialias = true, StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
            using SKPath path = new();
            List<SKPoint> points = [];
            for (int pointIndex = 0; pointIndex < item.Points.Count; pointIndex++)
            {
                float x = plot.Left + pointIndex * plot.Width / Math.Max(1, item.Points.Count - 1);
                float y = plot.Bottom - (float)(Math.Abs(item.Points[pointIndex].Value) / maximum) * plot.Height;
                points.Add(new SKPoint(x, y));
                if (pointIndex == 0) path.MoveTo(x, y); else path.LineTo(x, y);
            }
            canvas.DrawPath(path, paint);
            if (!string.IsNullOrWhiteSpace(item.MarkerStyle) && !string.Equals(item.MarkerStyle, "None", StringComparison.OrdinalIgnoreCase))
            {
                paint.Style = SKPaintStyle.Fill;
                foreach (SKPoint point in points) DrawChartMarker(canvas, point, paint, item.MarkerStyle);
            }
        }
    }

    /// <summary>返回可在同一 PDF 笛卡尔坐标系组合绘制的系列类型。</summary>
    private static ChartKind GetChartSeriesKind(ChartLayoutSeries series, ChartKind chartKind) => series.Kind is ChartKind.Bar or ChartKind.Line or ChartKind.Area ? series.Kind.Value : chartKind;

    /// <summary>在 PDF 矢量画布绘制 FastReport 常用数据点标记；未知样式回退为圆形。</summary>
    private static void DrawChartMarker(SKCanvas canvas, SKPoint point, SKPaint paint, string markerStyle)
    {
        const float radius = 2.2f;
        if (string.Equals(markerStyle, "Square", StringComparison.OrdinalIgnoreCase)) canvas.DrawRect(point.X - radius, point.Y - radius, radius * 2, radius * 2, paint);
        else if (string.Equals(markerStyle, "Diamond", StringComparison.OrdinalIgnoreCase))
        {
            using SKPath path = new();
            path.MoveTo(point.X, point.Y - radius); path.LineTo(point.X + radius, point.Y); path.LineTo(point.X, point.Y + radius); path.LineTo(point.X - radius, point.Y); path.Close();
            canvas.DrawPath(path, paint);
        }
        else canvas.DrawCircle(point, radius, paint);
    }

    /// <summary>兼容新旧布局结构并返回至少含一个数据点的图表系列。</summary>
    private static IReadOnlyList<ChartLayoutSeries> GetEffectiveChartSeries(ChartLayoutContent chart)
    {
        ChartLayoutSeries[] declared = chart.Series.Where(series => series.Points.Count > 0).ToArray();
        return declared.Length > 0 ? declared : chart.Points.Count == 0 ? [] : [new ChartLayoutSeries { Name = chart.Title, Points = chart.Points }];
    }

    /// <summary>绘制饼图；饼图按行业惯例仅使用首个系列，分类值形成扇区。</summary>
    private static void DrawPieChart(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutPoint> points)
    {
        double total = points.Sum(point => Math.Abs(point.Value));
        SKRect oval = Fit(plot, 100, 100);
        if (total <= 0) { using SKPaint empty = new() { Color = SKColors.LightGray, Style = SKPaintStyle.Fill }; canvas.DrawOval(oval, empty); return; }
        float startAngle = -90;
        for (int index = 0; index < points.Count; index++)
        {
            float sweep = (float)(Math.Abs(points[index].Value) / total * 360);
            using SKPaint paint = new() { Color = GetChartSeriesColor(new ChartLayoutSeries(), index), Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawArc(oval, startAngle, sweep, true, paint);
            startAngle += sweep;
        }
    }

    /// <summary>解析模板系列颜色；无效或未设置时使用稳定的商业报表调色板。</summary>
    private static SKColor GetChartSeriesColor(ChartLayoutSeries series, int index)
    {
        SKColor[] colors = [SKColor.Parse("#0969da"), SKColor.Parse("#2da44e"), SKColor.Parse("#bf8700"), SKColor.Parse("#cf222e"), SKColor.Parse("#8250df"), SKColor.Parse("#1b7c83")];
        return !string.IsNullOrWhiteSpace(series.Color) && SKColor.TryParse(series.Color, out SKColor color) ? color : colors[index % colors.Length];
    }
    private static void DrawShape(SKCanvas canvas, SKRect bounds, ShapeLayoutContent shape)
    {
        using SKPath path = SkiaShapePath.Create(bounds, shape, (float)ReportUnitConverter.PixelsToPoints(6));
        using SKPaint paint = new() { Color = ParseColor(shape.FillColor, SKColors.Transparent), Style = SKPaintStyle.Fill, IsAntialias = true };
        if (shape.Kind != ShapeKind.Polyline && shape.FillColor is not null) canvas.DrawPath(path, paint);
        paint.Color = ParseColor(shape.StrokeColor, SKColors.Black); paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = (float)Math.Max(.1, shape.StrokeWidth);
        canvas.DrawPath(path, paint);
    }

    private static void DrawLine(SKCanvas canvas, SKRect bounds, LineLayoutContent line, bool legacyFooter)
    {
        using SKPaint paint = new() { Color = ParseColor(line.Color, SKColors.Black), Style = SKPaintStyle.Stroke, StrokeWidth = (float)line.StrokeWidth, IsAntialias = true };
        if (line.DashPattern.Count > 0)
            paint.PathEffect = SKPathEffect.CreateDash(line.DashPattern.Select(value => (float)(value * line.StrokeWidth)).ToArray(), 0);
        // 旧版矢量导出使用伸展后页脚横线的外框终点。仅替换本笔坐标，不能改写后续图片和预览共享的准备快照。
        (double nx1, double ny1, double nx2, double ny2) = legacyFooter && !line.Diagonal && bounds.Width > bounds.Height && bounds.Height > 0
            ? (0d, 0d, 1d, 1d)
            : LineDrawingGeometry.GetEndpoints(line, bounds.Width, bounds.Height);
        SKPoint start = new(bounds.Left + (float)(nx1 * bounds.Width), bounds.Top + (float)(ny1 * bounds.Height));
        SKPoint end = new(bounds.Left + (float)(nx2 * bounds.Width), bounds.Top + (float)(ny2 * bounds.Height));
        canvas.DrawLine(start, end, paint);
        paint.PathEffect = null;
        float angle = (float)(Math.Atan2(end.Y - start.Y, end.X - start.X) * 180 / Math.PI);
        DrawLineCap(canvas, paint, line.StartCap, start, angle);
        DrawLineCap(canvas, paint, line.EndCap, end, angle + 180);
    }

    /// <summary>以端点为原点绘制 FastReport 圆、方、菱形或箭头线帽。</summary>
    private static void DrawLineCap(SKCanvas canvas, SKPaint paint, LineCapSettings cap, SKPoint point, float angle)
    {
        if (cap.Style == LineCapStyle.None) return;
        float width = (float)(Math.Clamp(cap.Width, .1, 100) * Math.Max(.1, paint.StrokeWidth));
        float height = (float)(Math.Clamp(cap.Height, .1, 100) * Math.Max(.1, paint.StrokeWidth));
        canvas.Save(); canvas.Translate(point.X, point.Y); canvas.RotateDegrees(angle);
        if (cap.Style == LineCapStyle.Circle) canvas.DrawOval(new SKRect(-height / 2, -width / 2, height / 2, width / 2), paint);
        else if (cap.Style == LineCapStyle.Square) canvas.DrawRect(new SKRect(-height / 2, -width / 2, height / 2, width / 2), paint);
        else
        {
            using SKPath path = new();
            if (cap.Style == LineCapStyle.Diamond) { path.MoveTo(-height / 2, 0); path.LineTo(0, -width / 2); path.LineTo(height / 2, 0); path.LineTo(0, width / 2); path.Close(); }
            else { path.MoveTo(0, 0); path.LineTo(height, -width / 2); path.MoveTo(0, 0); path.LineTo(height, width / 2); }
            canvas.DrawPath(path, paint);
        }
        canvas.Restore();
    }

    private void DrawCheckBox(SKCanvas canvas, SKRect bounds, CheckBoxLayoutContent checkBox, LayoutComponent style)
    {
        float size = Math.Min(bounds.Height, 14);
        SKRect box = new(bounds.Left, bounds.MidY - size / 2, bounds.Left + size, bounds.MidY + size / 2);
        using SKPaint paint = new() { Color = ParseColor(checkBox.CheckColor, SKColors.Black), Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f * (float)Math.Clamp(checkBox.CheckWidthRatio, .2, 2), IsAntialias = true };
        SkiaCheckBoxSymbol.Draw(canvas, bounds, box, checkBox, paint);
        if (string.IsNullOrEmpty(checkBox.Text)) return;
        DrawText(canvas, new SKRect(box.Right + 4, bounds.Top, bounds.Right, bounds.Bottom), checkBox.Text, style, TextHorizontalAlignment.Left, TextVerticalAlignment.Center);
    }

    private static string ToPlainText(RichTextLayoutContent richText)
    {
        return RichTextPlainTextConverter.ToPlainText(richText);
    }
    private void DrawSubreport(SKCanvas canvas, SKRect bounds, SubreportLayoutContent subreport, LayoutComponent style)
    {
        DrawBorder(canvas, bounds);
        if (subreport.ExpandedComponents.Count == 0) { DrawText(canvas, SKRect.Inflate(bounds, -2, -2), subreport.DiagnosticMessage ?? $"子报表: {subreport.TemplateReference}", style); return; }
        foreach (LayoutComponent child in subreport.ExpandedComponents) PaintComponent(canvas, child, new SKPoint(bounds.Left, bounds.Top));
    }

    private void DrawPlaceholder(SKCanvas canvas, SKRect bounds, string message, LayoutComponent style) { DrawBorder(canvas, bounds); DrawText(canvas, SKRect.Inflate(bounds, -2, -2), message, style); }
    /// <summary>普通边框先按96DPI像素转磅，再按Skia单精度限制和既有最小可见宽度处理。</summary>
    private static float GetBorderPointWidth(double pixelWidth)
    {
        double points = ReportBorderWidthConverter.ToPoints(pixelWidth);
        return points <= float.MaxValue ? Math.Max(.2f, (float)points) : .75f;
    }

    private static void DrawBorder(SKCanvas canvas, SKRect bounds) { using SKPaint paint = new() { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f }; canvas.DrawRect(bounds, paint); }

    private static SKImage? LoadImage(string source)
    {
        try
        {
            byte[]? bytes = null;
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) bytes = Convert.FromBase64String(source[(source.IndexOf(',') + 1)..]);
            else if (File.Exists(source)) bytes = File.ReadAllBytes(source);
            else if (source.Length > 32) { try { bytes = Convert.FromBase64String(source); } catch (FormatException) { } }
            return bytes is null ? null : SKImage.FromEncodedData(bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>描述纯文本片段及负责覆盖其全部字符的字体族。</summary>
    internal sealed record FontFamilyRun(string Text, string FontFamily);

    private static SKRect Fit(SKRect bounds, int width, int height) { float scale = Math.Min(bounds.Width / width, bounds.Height / height); float w = width * scale; float h = height * scale; return new SKRect(bounds.MidX - w / 2, bounds.MidY - h / 2, bounds.MidX + w / 2, bounds.MidY + h / 2); }
    private static SKRect ToRect(LayoutRectangle bounds, SKPoint offset) => new(ToPoint(bounds.Left) + offset.X, ToPoint(bounds.Top) + offset.Y, ToPoint(bounds.Left + bounds.Width) + offset.X, ToPoint(bounds.Top + bounds.Height) + offset.Y);
    private static float ToPoint(double millimeters) => (float)millimeters * PointsPerMillimeter;
    private static bool TryParseColor(string? value, out SKColor color) { if (SKColor.TryParse(value, out color)) return color.Alpha > 0; color = default; return false; }
    private static SKColor ParseColor(string? value, SKColor fallback) => SKColor.TryParse(value, out SKColor color) ? color : fallback;
}

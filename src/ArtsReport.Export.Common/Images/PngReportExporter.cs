using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>将全部报表页面按垂直方向拼接导出为 PNG 位图。</summary>
public sealed class PngReportExporter : IReportRenderer
{
    /// <summary>连续画布在每页后保留的灰色像素行。按物理页写出 TIFF 时跳过这些行。</summary>
    internal const int DisplayGap = 12;

    /// <summary>限制单次导出的所有页面像素，供画布与文件编码器在分配内存前统一检查。</summary>
    internal const int PixelLimit = 120_000_000;

    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Png;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 在进入含Skia类型的绘制方法之前解析直接DLL部署的原生库，避免类型初始化后无法重试。
        NativeGraphicsRuntime.EnsureWindowsLibraries();
        return RenderRasterAsync(context, Format, cancellationToken);
    }

    /// <summary>连续页面共用一次栅格绘制，最后按目标文件编码。打印的纸张截断仅应用于原 PNG 打印请求。</summary>
    /// <param name="context">本次使用的布局和输出设置。</param>
    /// <param name="format">由对应导出器固定的目标编码。</param>
    /// <param name="cancellationToken">页面、组件和编码之间的取消令牌。</param>
    /// <returns>编码完成的输出内容，不修改准备结果。</returns>
    internal static Task<RenderResult> RenderRasterAsync(RenderContext context, RenderFormat format, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var print = format == RenderFormat.Png ? context.FormatOptions as PngPrintOptions : null;
        var paper = format == RenderFormat.Png ? context.FormatOptions as PngPageOptions : null;
        if (paper is { Resolution: <= 0 })
            throw new ReportRenderingException("PNG 物理分辨率必须大于零。");
        var purpose = print is null ? context.Purpose : Layout.Output.RenderPurpose.Print;
        var pages = context.LayoutDocument.ForOutput(purpose, cancellationToken).Pages;
        var labels = Images.ZplRfidWriter.Collect(context, format, pages, cancellationToken);
        int gap = print is null && paper is null ? DisplayGap : 0;
        // 热敏纸连续进纸，不能把预览器的灰色分隔条送入打印机。
        var (width, height, paperSizes) = MeasureRaster(pages, format, print, paper);
        using SKBitmap bitmap = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(gap == 0 ? SKColors.White : new SKColor(238, 240, 243));
        float offset = 0;
        for (int i = 0; i < pages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = pages[i];
            using SKPaint pagePaint = new() { Color = SKColors.White, Style = SKPaintStyle.Fill };
            int pageWidth = paperSizes[2 * i], pageHeight = paperSizes[2 * i + 1];
            canvas.DrawRect(0, offset, pageWidth, pageHeight, pagePaint);
            // 拼接间距仅是展示平移，不能进入物理页边线相位；每页仍以自己的页面原点绘制。
            canvas.Save(); canvas.Translate(0, offset);
            // 向下一个整像素取整，避免负坐标、外描边或抗锯齿像素污染旧纸上方。
            if (page.ContinuationTop is double top)
            {
                double dpi = paper?.Resolution ?? LayoutUnitConverter.DefaultDpi;
                canvas.ClipRect(new SKRect(0, (float)Math.Ceiling(top * dpi / 25.4), pageWidth, pageHeight));
            }
            if (gap == 0 || Images.RasterImageEncoder.IsPaperFormat(format)) canvas.ClipRect(SKRect.Create(pageWidth, pageHeight));
            // 先按物理纸张像素裁剪，再把布局绘图单位映射到原生画布。文字、条码与图片均在目标 DPI 直接绘制。
            if (paper is not null) canvas.Scale((float)(paper.Resolution / LayoutUnitConverter.DefaultDpi));
            try
            {
                foreach (var (band, component) in page.EnumeratePaintOperations())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (component is null) SkiaBandPainter.Draw(canvas, band, LayoutUnitConverter.DefaultDpi);
                    else DrawComponent(canvas, component, print, paper is not null);
                }
            }
            finally { canvas.Restore(); }
            offset += pageHeight + gap;
        }
        return Task.FromResult(Images.RasterImageEncoder.Encode(bitmap, format, paperSizes, paper, cancellationToken, labels));
    }

    /// <summary>统一计算连续画布尺寸，在分配 Canvas 或本机位图前校验总像素，空报表保留一个像素。</summary>
    /// <param name="pages">保持原始顺序的物理页面。</param>
    /// <param name="format">用于错误提示的文件编码。</param>
    /// <param name="print">仅用于原生连续纸打印的尺寸策略，普通文件为空。</param>
    /// <returns>连续画布的宽高，以及按页顺序交替存放宽、高的整像素数组，不依赖 HTML 尺寸的小数精度。</returns>
    /// <exception cref="ReportRenderingException">纸张尺寸无效或合计像素超过预算时禁止分配位图。</exception>
    internal static (int Width, int Height, int[] PaperSizes) MeasureRaster(IReadOnlyList<ReportLayoutPage> pages,
        RenderFormat format, PngPrintOptions? print) => MeasureRaster(pages, format, print, null);

    /// <summary>按目标 DPI 从毫米直接换算尺寸，在创建本机画布前检查总像素预算。</summary>
    /// <param name="pages">按输出条件筛选的物理页。</param>
    /// <param name="format">用于预算超限诊断的目标格式。</param>
    /// <param name="print">可选的旧连续纸截断规则。</param>
    /// <param name="paper">可选的物理分辨率，与旧连续纸选项互斥。</param>
    /// <returns>整体画布宽高及各页物理宽高，单位为像素。</returns>
    private static (int Width, int Height, int[] PaperSizes) MeasureRaster(IReadOnlyList<ReportLayoutPage> pages,
        RenderFormat format, PngPrintOptions? print, PngPageOptions? paper)
    {
        if (format == RenderFormat.Tiff && pages.Count > ushort.MaxValue)
            throw new ReportRenderingException("多页 TIFF 最多支持 65535 页，请分批导出。");
        int width = 1;
        long height = 0;
        double dpi = paper?.Resolution ?? LayoutUnitConverter.DefaultDpi;
        var paperSizes = new int[checked(2 * pages.Count)];
        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var pageWidth = paperSizes[2 * i] = PaperPixels(page.Width, dpi, print, paper);
            var pageHeight = paperSizes[2 * i + 1] = PaperPixels(page.Height, dpi, print, paper);
            width = Math.Max(width, pageWidth);
            height += (long)pageHeight + (print is null && paper is null ? DisplayGap : 0);
            if (height > PixelLimit / width)
                throw new ReportRenderingException($"{format.ToString().ToUpperInvariant()} 输出像素超过安全上限，请缩小页面或减少一次导出的页数。");
        }

        return (width, Math.Max(1, (int)height), paperSizes);
    }

    private static void DrawComponent(SKCanvas canvas, LayoutComponent component, PngPrintOptions? print, bool physicalPage)
    {
        // 指定物理分辨率时画布随后会把 96 DPI 坐标放大。提前向上取整会把贴纸边的笔画推到裁剪区外。
        // 旧宿主已经按实际内容框完成测量。文字和内嵌图片也要保留小数坐标，避免等比居中后再次偏移。
        var box = component.Bounds;
        SKRect bounds = physicalPage && component.Content is LineLayoutContent or TableLayoutContent or PictureLayoutContent or TextLayoutContent { ClipToObjectBounds: true }
            ? StrokeBounds(box)
            : new(ToPixel(box.Left), ToPixel(box.Top), ToPixel(box.Right), ToPixel(box.Bottom));
        if (TryColor(component.Background, out SKColor background)) { using SKPaint fill = new() { Color = background }; canvas.DrawRect(bounds, fill); }
        switch (component.Content)
        {
            case TextLayoutContent { IsCellular: true } text: DrawCellularText(canvas, bounds, text, component); break;
            case TextLayoutContent text: DrawText(canvas, bounds, text.Text, component); break;
            case ZipCodeLayoutContent zipCode: DrawZipCode(canvas, bounds, zipCode, component); break;
            case RichTextLayoutContent { IsRtf: true, ConvertRichText: true } rich: DrawRtfText(canvas, bounds, rich, component); break;
            case RichTextLayoutContent rich: DrawText(canvas, bounds, RichTextPlainTextConverter.ToPlainText(rich), component); break;
            case TableLayoutContent table: DrawTable(canvas, bounds, table, component, physicalPage); break;
            case ShapeLayoutContent shape: DrawShape(canvas, bounds, shape); break;
            case LineLayoutContent line: DrawLine(canvas, bounds, line); break;
            case CheckBoxLayoutContent check: DrawCheckBox(canvas, bounds, check, component); break;
            case PictureLayoutContent picture: DrawPicture(canvas, bounds, picture, component); break;
            case BarcodeLayoutContent barcode: DrawBarcode(canvas, bounds, barcode, component, print?.UseWebQrLayout == true); break;
            case ChartLayoutContent chart: DrawChart(canvas, bounds, chart, component); break;
            case ContainerLayoutContent or SubreportLayoutContent: DrawChildren(canvas, bounds, component.GetChildren(), print, physicalPage); break;
        }
        // 表格外沿归各单元格所有，不能用组件外框覆盖None或局部边色。
        if (component.Content is not TableLayoutContent && component.BorderLines != ReportBorderLines.None)
            DrawRectangleBorder(canvas, physicalPage ? StrokeBounds(box) : bounds, component.BorderLines, component.BorderColor, component.BorderWidth);
    }

    /// <summary>将毫米端点转换为未取整的逻辑像素。负坐标由纸张裁剪，不能先夹到零而改变斜率。</summary>
    /// <param name="box">归一化后的布局矩形，允许横线零高或竖线零宽。</param>
    /// <returns>由当前画布统一缩放到目标 DPI 的坐标。</returns>
    private static SKRect StrokeBounds(LayoutRectangle box) => new(
        (float)LayoutUnitConverter.MillimetersToPixels(box.Left), (float)LayoutUnitConverter.MillimetersToPixels(box.Top),
        (float)LayoutUnitConverter.MillimetersToPixels(box.Right), (float)LayoutUnitConverter.MillimetersToPixels(box.Bottom));

    /// <summary>将父组件局部坐标映射到页面，按父边界裁剪子项，防止越界内容覆盖邻近区域。</summary>
    /// <param name="canvas">当前页面的像素画布。</param>
    /// <param name="bounds">父组件在当前坐标系中的范围。</param>
    /// <param name="children">已经按用途筛选的子项，顺序对应原始绘制顺序。</param>
    /// <param name="print">从父页面继承的打印设置，可为空。</param>
    /// <param name="physicalPage">是否使用物理纸张的子像素笔画。</param>
    private static void DrawChildren(SKCanvas canvas, SKRect bounds, IReadOnlyList<LayoutComponent> children, PngPrintOptions? print, bool physicalPage)
    {
        canvas.Save();
        try
        {
            canvas.ClipRect(bounds);
            canvas.Translate(bounds.Left, bounds.Top);
            foreach (var child in children) DrawComponent(canvas, child, print, physicalPage);
        }
        finally { canvas.Restore(); }
    }

    /// <summary>按像素语义绘制选定四边，不把部分框闭合，也不覆盖表格显式无框。</summary>
    private static void DrawRectangleBorder(SKCanvas canvas, SKRect bounds, ReportBorderLines lines, string? color, double width)
    {
        if ((lines & ReportBorderLines.All) == ReportBorderLines.None) return;
        using SKPaint paint = new() { Color = Color(color), Style = SKPaintStyle.Stroke, StrokeWidth = GetBorderPixelWidth(width), IsAntialias = true };
        if (lines.HasFlag(ReportBorderLines.Left)) canvas.DrawLine(bounds.Left, bounds.Top, bounds.Left, bounds.Bottom, paint);
        if (lines.HasFlag(ReportBorderLines.Top)) canvas.DrawLine(bounds.Left, bounds.Top, bounds.Right, bounds.Top, paint);
        if (lines.HasFlag(ReportBorderLines.Right)) canvas.DrawLine(bounds.Right, bounds.Top, bounds.Right, bounds.Bottom, paint);
        if (lines.HasFlag(ReportBorderLines.Bottom)) canvas.DrawLine(bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom, paint);
    }

    /// <summary>普通边框使用像素，不做毫米或磅转换；保留细线，超过Skia单精度范围回退1。</summary>
    private static float GetBorderPixelWidth(double width)
    {
        double normalized = ReportBorderWidthConverter.NormalizePixels(width);
        return normalized <= float.MaxValue ? Math.Max(.2f, (float)normalized) : 1;
    }

    /// <summary>消费准备模块而非仅输出条码值；说明文字仍复用现有字体/裁剪链，不能溢出组件。</summary>
    private static void DrawBarcode(SKCanvas canvas, SKRect bounds, BarcodeLayoutContent barcode, LayoutComponent component, bool webLayout)
    {
        SKRect modules = bounds;
        SKRect? caption = null;
        if (webLayout && barcode.MatrixSize > 0)
        {
            if (barcode.ShowText && bounds.Height > 18)
            {
                modules.Bottom -= 18;
                caption = new SKRect(bounds.Left, modules.Bottom, bounds.Right, bounds.Bottom);
            }
            float quiet = Math.Min(modules.Width / (barcode.MatrixSize + 8), modules.Height / (barcode.MatrixRows + 8)) * 4;
            modules.Inflate(-quiet, -quiet);
        }
        caption = SkiaBarcodePainter.DrawModules(canvas, modules, barcode, new(Color(component.Foreground), 96f / 72)) ?? caption;
        if (barcode.Modules.Count == 0) { DrawText(canvas, bounds, barcode.DiagnosticMessage ?? barcode.Value, component); return; }
        if (caption is not { Width: > 0, Height: > 0 } textBounds) return;
        canvas.Save();
        try
        {
            canvas.ClipRect(textBounds);
            // DrawText默认靠左；条码说明使用独立样式视图居中，不修改调用方准备结果。
            DrawText(canvas, textBounds, barcode.Value, new LayoutComponent
            {
                FontFamily = component.FontFamily, FontSize = component.FontSize, Bold = component.Bold, Italic = component.Italic,
                Foreground = component.Foreground, Content = new TextLayoutContent { HorizontalAlignment = TextHorizontalAlignment.Center, WordWrap = false },
            });
        }
        finally { canvas.Restore(); }
    }

    /// <summary>使用共享图表编码器绘制 PNG，避免独立 PNG 导出只留下标题而丢失数据图形。</summary>
    private static void DrawChart(SKCanvas canvas, SKRect bounds, ChartLayoutContent chart, LayoutComponent component)
    {
        if (!ChartPngEncoder.TryEncode(chart, component.Bounds.Width, component.Bounds.Height, out byte[] content))
        {
            DrawText(canvas, bounds, chart.DiagnosticMessage ?? chart.Title, component);
            return;
        }
        using SKImage? image = SKImage.FromEncodedData(content);
        if (image is not null) canvas.DrawImage(image, bounds);
    }

    /// <summary>按统一端点、虚线和线帽语义绘制 PNG 直线。</summary>
    private static void DrawLine(SKCanvas canvas, SKRect bounds, LineLayoutContent line)
    {
        using SKPaint paint = new() { Color = Color(line.Color), Style = SKPaintStyle.Stroke, StrokeWidth = (float)ReportUnitConverter.PointsToPixels(Math.Max(.1, line.StrokeWidth)), IsAntialias = true };
        if (line.DashPattern.Count > 0) paint.PathEffect = SKPathEffect.CreateDash(line.DashPattern.Select(value => (float)(value * paint.StrokeWidth)).ToArray(), 0);
        (double nx1, double ny1, double nx2, double ny2) = LineDrawingGeometry.GetEndpoints(line, bounds.Width, bounds.Height);
        SKPoint start = new(bounds.Left + (float)(nx1 * bounds.Width), bounds.Top + (float)(ny1 * bounds.Height));
        SKPoint end = new(bounds.Left + (float)(nx2 * bounds.Width), bounds.Top + (float)(ny2 * bounds.Height));
        canvas.DrawLine(start, end, paint);
        paint.PathEffect = null;
        float angle = (float)(Math.Atan2(end.Y - start.Y, end.X - start.X) * 180 / Math.PI);
        DrawLineCap(canvas, paint, line.StartCap, start, angle);
        DrawLineCap(canvas, paint, line.EndCap, end, angle + 180);
    }

    /// <summary>绘制一个相对线宽缩放的端点线帽。</summary>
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

    /// <summary>使用共享邮编笔画绘制 PNG，辅助格线使用较低透明度。</summary>
    private static void DrawZipCode(SKCanvas canvas, SKRect bounds, ZipCodeLayoutContent content, LayoutComponent component)
    {
        foreach (ZipCodeLayoutStroke stroke in content.Strokes)
        {
            SKColor color = Color(component.Foreground);
            if (stroke.Kind == ZipCodeStrokeKind.Grid) color = color.WithAlpha(96);
            using SKPaint paint = new() { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, ToPixel(stroke.Width)), StrokeCap = SKStrokeCap.Round, IsAntialias = true };
            canvas.DrawLine(bounds.Left + ToPixel(stroke.X1), bounds.Top + ToPixel(stroke.Y1), bounds.Left + ToPixel(stroke.X2), bounds.Top + ToPixel(stroke.Y2), paint);
        }
    }

    /// <summary>RTF共用实际字体段、颜色和行框；背景/边框仍由组件主入口绘制，不改变纯文本降级开关。</summary>
    private static void DrawRtfText(SKCanvas canvas, SKRect bounds, RichTextLayoutContent content, LayoutComponent component)
    {
        using var block = SkiaRichTextBlock.Create(content, component, new()
        { UnitsPerPoint = 96f / 72, MaximumWidth = bounds.Width, PicturesInParagraph = content.PicturesInParagraph });
        canvas.Save();
        try { canvas.ClipRect(bounds); block.Draw(canvas, bounds.Left, bounds.Top); }
        finally { canvas.Restore(); }
    }

    /// <summary>按完整行块定位文字，固定组件裁剪先于中心旋转，底色和边框由外层独立绘制。</summary>
    private static void DrawText(SKCanvas canvas, SKRect bounds, string text, LayoutComponent component)
    {
        using SKTypeface typeface = SkiaTextStyle.CreateTypeface(component);
        using SKPaint paint = new() { Color = Color(component.Foreground), TextSize = (float)(component.FontSize ?? 10) * 96 / 72, Typeface = typeface, IsAntialias = true };
        TextLayoutContent? options = component.Content as TextLayoutContent;
        SKRect outer = bounds;
        bool explicitPadding = options?.Padding is not null;
        if (options?.Padding is { } padding)
        {
            var content = ReportPaddingGeometry.ContentBounds(new(bounds.Left, bounds.Top, bounds.Width, bounds.Height), padding, 96 / 25.4);
            bounds = new((float)content.Left, (float)content.Top, (float)content.Right, (float)content.Bottom);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
        }
        float horizontalInset = explicitPadding ? 0 : 2, verticalInset = explicitPadding ? 0 : 1;
        paint.TextAlign = options?.HorizontalAlignment switch { TextHorizontalAlignment.Center => SKTextAlign.Center, TextHorizontalAlignment.Right => SKTextAlign.Right, _ => SKTextAlign.Left };
        float x = paint.TextAlign switch { SKTextAlign.Center => bounds.MidX, SKTextAlign.Right => bounds.Right - horizontalInset, _ => bounds.Left + horizontalInset };
        float Measure(string candidate) => SkiaShapedTextLine.MeasureWidth(candidate, component, paint.TextSize);
        IReadOnlyList<string> lines = options?.MeasuredLines is { } measuredLines && options.Text == text
            ? measuredLines : MeasuredTextLineBreaker.BreakLines(text, bounds.Width - 2 * horizontalInset, candidate => Measure(candidate), options?.WordWrap ?? false);
        if (options is { Trimming: not TextTrimming.None })
            lines = lines.Select(line => MeasuredTextLineBreaker.TrimLine(line, bounds.Width - 2 * horizontalInset, options.Trimming, candidate => Measure(candidate))).ToArray();
        float advance = options?.FixedLineHeight is > 0 ? ToPixel(options.FixedLineHeight)
            : options?.LineHeight is > 0 ? paint.TextSize * (float)options.LineHeight : paint.FontMetrics.Descent - paint.FontMetrics.Ascent;
        var shapedLines = SkiaShapedTextLine.CreateLines(lines, component, paint.TextSize, paint.Color, bounds.Width - 2 * horizontalInset);
        try
        {
            float Advance(SkiaShapedTextLine line) => options is { UseFontMetricsLineHeight: true, LineHeight: <= 0, FixedLineHeight: <= 0 } ? line.LineHeight : advance;
            float blockHeight = shapedLines.Sum(Advance);
            float top = options?.VerticalAlignment switch
            {
                TextVerticalAlignment.Center => bounds.MidY - blockHeight / 2,
                TextVerticalAlignment.Bottom => bounds.Bottom - blockHeight - verticalInset,
                _ => bounds.Top + verticalInset,
            };
            canvas.Save(); canvas.ClipRect(options?.ClipToObjectBounds == true ? outer : bounds);
            if (options is { Angle: not 0 }) canvas.RotateDegrees((float)options.Angle, bounds.MidX, bounds.MidY);
            foreach (var shaped in shapedLines)
            {
                float left = paint.TextAlign switch { SKTextAlign.Center => x - shaped.Width / 2, SKTextAlign.Right => x - shaped.Width, _ => x };
                shaped.Draw(canvas, left, top - shaped.Ascent, raster: true);
                top += Advance(shaped);
            }
            canvas.Restore();
        }
        finally { foreach (var line in shapedLines) line.Dispose(); }
    }

    /// <summary>使用布局层确定的格阵绘制 PNG，避免位图端重新推导格尺寸。</summary>
    private static void DrawCellularText(SKCanvas canvas, SKRect bounds, TextLayoutContent content, LayoutComponent component)
    {
        using SKTypeface typeface = SkiaTextStyle.CreateTypeface(component);
        using SKPaint textPaint = new() { Color = Color(component.Foreground), TextSize = (float)(component.FontSize ?? 10) * 96 / 72, Typeface = typeface, IsAntialias = true, TextAlign = SKTextAlign.Center };
        using SKPaint border = new() { Color = Color(component.BorderColor), Style = SKPaintStyle.Stroke, StrokeWidth = GetBorderPixelWidth(component.BorderWidth), IsAntialias = true };
        using var cellEffect = SkiaShapeFill.CellBorder(content.CellBorderStyle, border.StrokeWidth);
        border.PathEffect = cellEffect;
        foreach (CellularTextLayoutCell cell in content.Cells)
        {
            SKRect cellBounds = new(bounds.Left + ToPixel(cell.Bounds.Left), bounds.Top + ToPixel(cell.Bounds.Top), bounds.Left + ToPixel(cell.Bounds.Right), bounds.Top + ToPixel(cell.Bounds.Bottom));
            canvas.DrawRect(cellBounds, border);
            if (!string.IsNullOrEmpty(cell.Text))
            {
                float baseline = cellBounds.MidY - (textPaint.FontMetrics.Ascent + textPaint.FontMetrics.Descent) / 2;
                canvas.DrawText(cell.Text, cellBounds.MidX, baseline, textPaint);
            }
        }
    }

    private static void DrawTable(SKCanvas canvas, SKRect bounds, TableLayoutContent table, LayoutComponent component, bool physicalPage)
    {
        IReadOnlyList<double> resolvedWidths = table.ResolveColumnWidths(bounds.Width);
        float[] columnWidths = resolvedWidths.Select(width => (float)width).ToArray();
        float[] rowTops = new float[table.Rows.Count + 1];
        rowTops[0] = bounds.Top;
        double bottom = component.Bounds.Top;
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            // 在毫米坐标累加，避免多行表格每行的取整误差向下传播，造成独立网格线和对应行底分离。
            double height = table.Rows[rowIndex].Height;
            bottom += height;
            rowTops[rowIndex + 1] = physicalPage ? (float)LayoutUnitConverter.MillimetersToPixels(bottom) : rowTops[rowIndex] + ToPixel(height);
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
                float left = bounds.Left + columnWidths.Take(columnIndex).Sum();
                float cellWidth = columnWidths.Skip(columnIndex).Take(columnSpan).Sum();
                SKRect cellBounds = new(left, rowTops[rowIndex], left + cellWidth, rowTops[Math.Min(table.Rows.Count, rowIndex + rowSpan)]);
                LayoutComponent style = TableCellStyleResolver.Resolve(component, cell);
                if (TryColor(style.Background, out SKColor background))
                {
                    using SKPaint fill = new() { Color = background, Style = SKPaintStyle.Fill };
                    canvas.DrawRect(cellBounds, fill);
                }
                const double scale = 96 / 25.4;
                SkiaTableBorderPainter.Draw(canvas, TableBorderGeometry.Create(
                    new(cellBounds.Left / scale, cellBounds.Top / scale, cellBounds.Width / scale, cellBounds.Height / scale), component, cell, scale));
                DrawText(canvas, cell.Padding is null ? SKRect.Inflate(cellBounds, -2, -1) : cellBounds, cell.Text, style);
                for (int rowOffset = 0; rowOffset < rowSpan; rowOffset++) for (int columnOffset = 0; columnOffset < columnSpan; columnOffset++) occupied.Add((rowIndex + rowOffset, columnIndex + columnOffset));
                columnIndex += columnSpan;
            }
        }
    }

    private static void DrawShape(SKCanvas canvas, SKRect bounds, ShapeLayoutContent shape)
    {
        using SKPath path = SkiaShapePath.Create(bounds, shape, 6);
        using SKPaint paint = new() { Color = Color(shape.FillColor, SKColors.Transparent), Style = SKPaintStyle.Fill, IsAntialias = true };
        SkiaShapeFill.Draw(canvas, bounds, path, shape, paint, 1);
        paint.Color = Color(shape.StrokeColor); paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = (float)ReportUnitConverter.PointsToPixels(Math.Max(.1, shape.StrokeWidth));
        canvas.DrawPath(path, paint);
    }

    private static void DrawCheckBox(SKCanvas canvas, SKRect bounds, CheckBoxLayoutContent check, LayoutComponent component)
    {
        float size = Math.Min(16, bounds.Height);
        SKRect box = new(bounds.Left, bounds.Top, bounds.Left + size, bounds.Top + size);
        using SKPaint paint = new() { Color = Color(check.CheckColor), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * (float)Math.Clamp(check.CheckWidthRatio, .2, 2), IsAntialias = true };
        SkiaCheckBoxSymbol.Draw(canvas, bounds, box, check, paint);
        if (string.IsNullOrEmpty(check.Text)) return;
        DrawText(canvas, new SKRect(box.Right + 3, bounds.Top, bounds.Right, bounds.Bottom), check.Text, component);
    }

    private static void DrawPicture(SKCanvas canvas, SKRect bounds, PictureLayoutContent picture, LayoutComponent component)
    {
        try
        {
            string source = PictureImageProcessor.ApplyTransparentColor(picture.Source, picture.TransparentColor);
            byte[]? bytes = source.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(source[(source.IndexOf(',') + 1)..]) : File.Exists(source) ? File.ReadAllBytes(source) : null;
            using SKImage? image = bytes is null ? null : SKImage.FromEncodedData(bytes);
            if (image is not null)
            {
                SKRect content = new(bounds.Left + (float)picture.PaddingLeft, bounds.Top + (float)picture.PaddingTop, bounds.Right - (float)picture.PaddingRight, bounds.Bottom - (float)picture.PaddingBottom);
                if (content.Width <= 0 || content.Height <= 0) return;
                SKRect destination = picture.SizeMode switch
                {
                    PictureSizeMode.Normal => AlignPicture(content, Math.Min(content.Width, image.Width), Math.Min(content.Height, image.Height), picture.ImageAlign),
                    PictureSizeMode.Contain => FitPicture(content, image.Width, image.Height, false, picture.ImageAlign),
                    PictureSizeMode.Cover => FitPicture(content, image.Width, image.Height, true, picture.ImageAlign),
                    _ => content,
                };
                using SKPaint paint = new() { FilterQuality = SKFilterQuality.High, Color = SKColors.White.WithAlpha((byte)Math.Round((1 - Math.Clamp(picture.Transparency, 0, 1)) * 255)) };
                using SKColorFilter? grayscaleFilter = picture.Grayscale ? SKColorFilter.CreateColorMatrix([.2126f,.7152f,.0722f,0,0,.2126f,.7152f,.0722f,0,0,.2126f,.7152f,.0722f,0,0,0,0,0,1,0]) : null;
                paint.ColorFilter = grayscaleFilter;
                canvas.Save();
                canvas.ClipRect(content);
                using SKPath? shapePath = CreatePictureShapePath(content, picture.Shape);
                if (shapePath is not null) canvas.ClipPath(shapePath, SKClipOperation.Intersect, true);
                canvas.RotateDegrees(picture.Angle, content.MidX, content.MidY);
                if (picture.Tile)
                {
                    for (float top = content.Top; top < content.Bottom; top += Math.Max(1, image.Height))
                        for (float left = content.Left; left < content.Right; left += Math.Max(1, image.Width))
                            canvas.DrawImage(image, new SKRect(left, top, left + image.Width, top + image.Height), paint);
                }
                else canvas.DrawImage(image, destination, paint);
                canvas.Restore();
                return;
            }
        }
        catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException) { }
        if (picture.ShowErrorImage) DrawText(canvas, bounds, $"▧ {picture.Source}", component);
    }

    /// <summary>按 Contain 或 Cover 计算图片等比目标矩形。</summary>
    private static SKRect FitPicture(SKRect bounds, int width, int height, bool cover, PictureImageAlign alignment)
    {
        float scale = cover ? Math.Max(bounds.Width / width, bounds.Height / height) : Math.Min(bounds.Width / width, bounds.Height / height);
        return AlignPicture(bounds, width * scale, height * scale, alignment);
    }

    /// <summary>按 FastReport 九宫格对齐计算目标矩形，Cover 超出部分由调用方裁剪。</summary>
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

    /// <summary>创建图片商业裁剪形状；矩形返回 null 以避免无意义的额外裁剪。</summary>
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

    private static string StripHtml(string value) => System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(value, "<[^>]+>", string.Empty));
    /// <summary>计算物理纸张尺寸。常规预览沿用向上取整，兼容打印可选择截断。</summary>
    /// <param name="millimeters">纸张某一边的毫米长度。</param>
    /// <param name="dpi">实际输出的每英寸像素数。</param>
    /// <param name="print">旧连续纸打印入口允许按像素截断。</param>
    /// <param name="paper">旧桌面导出仅在分图入口启用历史纸面单位，预览和打印继续使用物理毫米。</param>
    /// <returns>至少一个像素的有效尺寸。</returns>
    private static int PaperPixels(double millimeters, double dpi, PngPrintOptions? print, PngPageOptions? paper)
    {
        double pixels = paper?.UseLegacyPaperPixels == true
            ? Math.Truncate(millimeters * 3.78 * dpi / LayoutUnitConverter.DefaultDpi)
            : LayoutUnitConverter.MillimetersToPixels(millimeters, dpi);
        if (!double.IsFinite(pixels) || pixels < 0 || pixels > int.MaxValue)
            throw new ReportRenderingException("位图纸张尺寸超出有效像素范围。");
        return Math.Max(1, (int)(print?.TruncatePaperPixels == true ? pixels : Math.Ceiling(pixels)));
    }

    private static int ToPixel(double millimeters) => Math.Max(0, (int)Math.Ceiling(LayoutUnitConverter.MillimetersToPixels(millimeters)));
    private static bool TryColor(string? value, out SKColor color) => SKColor.TryParse(value, out color) && color.Alpha > 0;
    private static SKColor Color(string? value, SKColor? fallback = null) => SKColor.TryParse(value, out SKColor color) ? color : fallback ?? SKColors.Black;
}

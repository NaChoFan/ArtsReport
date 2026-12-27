using System.Buffers.Binary;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>将单个已过滤的物理页面按绘制顺序展开为演示对象，不改写原布局。</summary>
internal sealed class SlideBuilder(PresentationPackage package)
{
    private const double MillimetersPerPoint = 25.4 / 72;
    private readonly List<SlideDrawing> _items = [];

    /// <summary>依次展开底层水印、各报表带的页面绝对坐标对象和顶层水印。</summary>
    /// <param name="page">经过输出用途过滤的物理页。</param>
    /// <returns>保留叠放次序的演示对象。</returns>
    internal IReadOnlyList<SlideDrawing> Build(ReportLayoutPage page)
    {
        package.Token.ThrowIfCancellationRequested();
        Watermark(page, false);
        foreach (LayoutBand band in page.Bands)
            foreach (LayoutComponent component in band.Components)
                Component(component, 0, 0);
        Watermark(page, true);
        return _items;
    }

    /// <summary>校验绘制坐标和单文稿预算，避免生成无法表示的坐标。</summary>
    /// <param name="item">待绘制对象。</param>
    private void Add(SlideDrawing item)
    {
        var b = item.Bounds;
        if (!double.IsFinite(b.Left) || !double.IsFinite(b.Top) || !double.IsFinite(b.Right) || !double.IsFinite(b.Bottom)
            || b.Width < 0 || b.Height < 0 || !double.IsFinite(item.Width) || !double.IsFinite(item.Opacity))
            throw new ReportRenderingException("幻灯片对象的坐标、尺寸或笔画无效。");
        package.Count(item);
        _items.Add(item);
    }

    /// <summary>按图片与文字各自指定的层级写入页面水印。</summary>
    /// <param name="page">物理页。</param>
    /// <param name="onTop">是否位于正文上方。</param>
    private void Watermark(ReportLayoutPage page, bool onTop)
    {
        if (page.Watermark is not { } mark) return;
        LayoutRectangle bounds = new(0, 0, page.Width, page.Height);
        if (mark.ShowImageOnTop == onTop && !string.IsNullOrWhiteSpace(mark.ImageBase64))
            Picture(bounds, "图片水印", mark.ImageBase64, mark.ImageSize != WatermarkImageSize.Stretch,
                PictureImageAlign.Center_Center, mark.ImageTransparency);
        if (mark.ShowTextOnTop != onTop || string.IsNullOrEmpty(mark.Text)) return;
        var text = new TextLayoutContent
        {
            HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center,
            Angle = mark.TextRotation switch
            {
                WatermarkTextRotation.Vertical => 90, WatermarkTextRotation.ForwardDiagonal => -45,
                WatermarkTextRotation.BackwardDiagonal => 45, _ => 0,
            },
        };
        Add(new(bounds, "文字水印", mark.Text, new()
        {
            Content = text, FontFamily = mark.FontFamily, FontSize = mark.FontSize, Foreground = mark.TextColor,
        }));
    }

    /// <summary>叠加容器相对偏移并根据实际内容类型选择可编辑或位图表达。</summary>
    /// <param name="component">当前组件快照。</param>
    /// <param name="x">父级横向偏移，毫米。</param>
    /// <param name="y">父级纵向偏移，毫米。</param>
    private void Component(LayoutComponent component, double x, double y)
    {
        package.Token.ThrowIfCancellationRequested();
        var b = component.Bounds with { Left = x + component.Bounds.Left, Top = y + component.Bounds.Top };
        string name = component.SourceName;
        if (SlideDrawing.Color(component.Background) is { } fill) Add(new(b, name, Fill: fill));
        switch (component.Content)
        {
            case TextLayoutContent { IsCellular: true, Cells.Count: > 0 } text:
                foreach (var cell in text.Cells)
                    Text(cell.Bounds with { Left = b.Left + cell.Bounds.Left, Top = b.Top + cell.Bounds.Top }, name, cell.Text, component);
                break;
            case TextLayoutContent text:
                Text(b, name, text.Text, component);
                break;
            case RichTextLayoutContent rich:
                Text(b, name, RichTextPlainTextConverter.ToPlainText(rich), component);
                break;
            case ZipCodeLayoutContent zip:
                Text(b, name, zip.Text, component);
                break;
            case CheckBoxLayoutContent check:
                Text(b, name, $"{CheckBoxSymbolFormatter.GetSymbol(check)} {check.Text}", component);
                break;
            case ShapeLayoutContent shape:
                Add(new(b, name, Shape: shape.Kind, Fill: shape.FillColor, Stroke: shape.StrokeColor,
                    Width: shape.StrokeWidth * MillimetersPerPoint, Points: shape.Points));
                break;
            case LineLayoutContent line:
                var (x1, y1, x2, y2) = LineDrawingGeometry.GetEndpoints(line, b.Width, b.Height);
                Line(name, b.Left + x1 * b.Width, b.Top + y1 * b.Height, b.Left + x2 * b.Width,
                    b.Top + y2 * b.Height, line.Color, line.StrokeWidth * MillimetersPerPoint, line.DashPattern.Count != 0);
                break;
            case TableLayoutContent table:
                Table(b, component, table);
                return;
            case ContainerLayoutContent or SubreportLayoutContent:
                foreach (var child in component.GetChildren()) Component(child, b.Left, b.Top);
                break;
            case PictureLayoutContent picture:
                Picture(b, name, picture.Source, picture.SizeMode == PictureSizeMode.Contain, picture.ImageAlign, picture.Transparency);
                break;
            case BarcodeLayoutContent barcode:
                Barcode(b, name, component, barcode);
                break;
            case ChartLayoutContent chart:
                if (!OperatingSystem.IsBrowser() && ChartPngEncoder.TryEncode(chart, b.Width, b.Height, out var png))
                    Add(new(b, name, Image: package.Image(png)));
                else
                {
                    // 浏览器没有原生 Skia，仍保留图表标题与可编辑的系列数据。
                    var series = chart.Series.Count == 0 ? [new ChartLayoutSeries { Points = chart.Points }] : chart.Series;
                    var values = series.SelectMany(s => s.Points.Select(p => FormattableString.Invariant($"{s.Name} {p.Category} {p.Value:G}")));
                    Text(b, name, string.Join("\n", values.Prepend(chart.Title)), component);
                }
                break;
        }
        if (component.BorderLines != ReportBorderLines.None)
            Border(b, component, new TableLayoutCell { BorderLines = component.BorderLines });
    }

    /// <summary>按统一的留白语义缩小文字内容区域，保留可编辑的文本和段落选项。</summary>
    /// <param name="bounds">外框。</param>
    /// <param name="name">对象名。</param>
    /// <param name="value">已经求值的内容。</param>
    /// <param name="style">文字样式。</param>
    private void Text(LayoutRectangle bounds, string name, string value, LayoutComponent style)
    {
        if (style.Content is TextLayoutContent { Padding: { } padding })
            bounds = ReportPaddingGeometry.ContentBounds(bounds, padding, 1);
        if (bounds.Width > 0 && bounds.Height > 0) Add(new(bounds, name, value, style));
    }

    /// <summary>编码一维、二维条码，矩阵保留含静区的实际宽高比，明文在独立的下方文本框中。</summary>
    /// <param name="b">条码区域。</param>
    /// <param name="name">对象名。</param>
    /// <param name="style">条码明文样式。</param>
    /// <param name="barcode">求值后的条码。</param>
    private void Barcode(LayoutRectangle b, string name, LayoutComponent style, BarcodeLayoutContent barcode)
    {
        if (!BarcodePngEncoder.TryEncode(barcode, out var data))
        {
            Text(b, name, barcode.DiagnosticMessage ?? barcode.Value, style);
            return;
        }
        double caption = barcode.ShowText ? Math.Min(b.Height / 3, (style.FontSize ?? 10) * MillimetersPerPoint * 1.4) : 0;
        var image = b with { Height = b.Height - caption };
        if (barcode.MatrixSize > 0)
            image = SlidePicture.Fit(image, BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)),
                BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20)), PictureImageAlign.Center_Center);
        Add(new(image, name, Image: package.Image(data)));
        if (caption > 0) Text(new(b.Left, b.Bottom - caption, b.Width, caption), name, barcode.Value, style);
    }

    /// <summary>只嵌入报表自带位图，读取失败时以固定诊断代替潜在的敏感来源字符串。</summary>
    /// <param name="b">容纳图片的矩形。</param>
    /// <param name="name">对象名。</param>
    /// <param name="source">内联图片。</param>
    /// <param name="contain">是否等比缩放。</param>
    /// <param name="align">图片对齐。</param>
    /// <param name="transparency">透明度。</param>
    private void Picture(LayoutRectangle b, string name, string source, bool contain, PictureImageAlign align, double transparency)
    {
        if (SlidePicture.Decode(source) is not { } image)
        {
            Add(new(b, name, "图片不可用"));
            return;
        }
        if (contain) b = SlidePicture.Fit(b, image.Width, image.Height, align);
        Add(new(b, name, Image: package.Image(image.Data, image.Extension), Opacity: 1 - Math.Clamp(transparency, 0, 1)));
    }

    /// <summary>把明确的端点统一规范为非负矩形和对角线方向。</summary>
    /// <param name="name">对象名。</param>
    /// <param name="x1">起点横坐标。</param>
    /// <param name="y1">起点纵坐标。</param>
    /// <param name="x2">终点横坐标。</param>
    /// <param name="y2">终点纵坐标。</param>
    /// <param name="color">线色。</param>
    /// <param name="width">毫米线宽。</param>
    /// <param name="dashed">是否为虚线。</param>
    private void Line(string name, double x1, double y1, double x2, double y2, string color, double width, bool dashed)
        => Add(new(new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1)),
            name, Stroke: color, Width: width, Line: true, Reverse: (x1 > x2) != (y1 > y2), Dashed: dashed));

    /// <summary>复用共享边线几何，包括双线、单边样式和按像素定义的物理宽度。</summary>
    /// <param name="bounds">边框区域。</param>
    /// <param name="style">组件。</param>
    /// <param name="cell">单元格边线覆盖。</param>
    private void Border(LayoutRectangle bounds, LayoutComponent style, TableLayoutCell cell)
    {
        foreach (var line in TableBorderGeometry.Create(bounds, style, cell, 1))
            Line(style.SourceName, line.X1, line.Y1, line.X2, line.Y2, line.Color, line.Width, line.DashPattern.Count > 0);
    }

    /// <summary>从已经分页的行列计算合并格矩形，分别写入色块、文本和独立边线。</summary>
    /// <param name="b">表格区域。</param>
    /// <param name="component">表格组件样式。</param>
    /// <param name="table">当前物理页的表格或矩阵片段。</param>
    private void Table(LayoutRectangle b, LayoutComponent component, TableLayoutContent table)
    {
        long positions = 0;
        foreach (var row in table.Rows)
        {
            package.Token.ThrowIfCancellationRequested();
            foreach (var cell in row.Cells)
            {
                positions += (long)Math.Max(1, cell.ColumnSpan) * Math.Max(1, cell.RowSpan);
                if (positions > 1_000_000) throw new ReportRenderingException("演示文稿单表跨格总数超过 100 万。");
            }
        }

        var widths = table.ResolveColumnWidths(b.Width);
        double[] lefts = new double[widths.Count + 1], tops = new double[table.Rows.Count + 1];
        lefts[0] = b.Left;
        tops[0] = b.Top;
        for (int i = 0; i < widths.Count; i++) lefts[i + 1] = lefts[i] + widths[i];
        for (int i = 0; i < table.Rows.Count; i++) tops[i + 1] = tops[i] + table.Rows[i].Height;
        int[] occupiedUntil = new int[widths.Count];
        for (int row = 0; row < table.Rows.Count; row++)
        {
            int column = 0;
            foreach (var cell in table.Rows[row].Cells)
            {
                while (column < widths.Count && occupiedUntil[column] > row) column++;
                int end = column + Math.Max(1, cell.ColumnSpan);
                int bottom = Math.Min(table.Rows.Count, row + Math.Max(1, cell.RowSpan));
                if (end > widths.Count) throw new ReportRenderingException("演示文稿表格合并区域超过列数。");
                LayoutRectangle bounds = new(lefts[column], tops[row], lefts[end] - lefts[column], tops[bottom] - tops[row]);
                var style = TableCellStyleResolver.Resolve(component, cell);
                if (style.Background is { } background) Add(new(bounds, component.SourceName, Fill: background));
                Text(bounds, component.SourceName, cell.Text, style);
                Border(bounds, component, cell);
                Array.Fill(occupiedUntil, bottom, column, end - column);
                column = end;
            }
        }
    }
}

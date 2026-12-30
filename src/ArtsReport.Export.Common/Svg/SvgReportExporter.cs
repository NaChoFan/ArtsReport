using System.Globalization;
using System.Net;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Rendering.WebMarkup;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>将全部报表页面导出为一个可缩放 SVG 文档。</summary>
public sealed partial class SvgReportExporter : IReportRenderer
{
    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Svg;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pages = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages;
        double width = pages.Count == 0 ? 1 : pages.Max(page => Px(page.Width));
        double height = Math.Max(1, pages.Sum(page => Px(page.Height) + 16));
        StringBuilder builder = new($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(height)}\" viewBox=\"0 0 {N(width)} {N(height)}\">");
        double offset = 0;
        int resourceIndex = 0;
        foreach (ReportLayoutPage page in pages)
        {
            builder.Append($"<g transform=\"translate(0 {N(offset)})\"><rect width=\"{N(Px(page.Width))}\" height=\"{N(Px(page.Height))}\" fill=\"white\"");
            if (page.ContinuationTop is double top)
            {
                // 旧纸上方保持空白，连预览用的灰色纸框也不画。对整组裁切以覆盖负坐标、描边及嵌套对象。
                string clipId = $"continuation-{resourceIndex++}";
                builder.Append($"/><defs><clipPath id=\"{clipId}\" clipPathUnits=\"userSpaceOnUse\"><rect x=\"0\" y=\"{N(Px(top))}\" width=\"{N(Px(page.Width))}\" height=\"{N(Px(Math.Max(0, page.Height - top)))}\"/></clipPath></defs><g clip-path=\"url(#{clipId})\">");
            }
            else builder.Append(" stroke=\"#999\"/>");
            foreach (var (band, component) in page.EnumeratePaintOperations())
            {
                if (component is not null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (component.IsVisible) AppendComponent(builder, component, $"rtf-{resourceIndex++}", cancellationToken);
                    continue;
                }
                LayoutRectangle area = band.Bounds;
                if (!string.IsNullOrWhiteSpace(band.Background))
                    builder.Append($"<rect class=\"band-fill\" x=\"{N(Px(area.Left))}\" y=\"{N(Px(area.Top))}\" width=\"{N(Px(area.Width))}\" height=\"{N(Px(area.Height))}\" fill=\"{C(band.Background)}\"/>");
                foreach (var stroke in TableBorderGeometry.CreateForBand(band, Px(1))) AppendStroke(builder, stroke, "band-border");
            }
            if (page.ContinuationTop.HasValue) builder.Append("</g>");
            builder.Append("</g>");
            offset += Px(page.Height) + 16;
        }
        builder.Append("</svg>");
        return Task.FromResult(new RenderResult(RenderFormat.Svg, "image/svg+xml; charset=utf-8", Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendComponent(StringBuilder builder, LayoutComponent component, string resourcePrefix, CancellationToken cancellationToken)
    {
        double x = Px(component.Bounds.Left), y = Px(component.Bounds.Top), width = Px(component.Bounds.Width), height = Px(component.Bounds.Height);
        string color = component.Foreground ?? "#000000";
        if (!string.IsNullOrWhiteSpace(component.Background)) builder.Append($"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" fill=\"{C(component.Background)}\"/>");
        switch (component.Content)
        {
            case TextLayoutContent { IsCellular: true } text: AppendCellularText(builder, x, y, text, color, component.FontSize ?? 10, component); break;
            case TextLayoutContent text: AppendMeasuredText(builder, x, y, width, height, text.Text, component); break;
            case ZipCodeLayoutContent zipCode: AppendZipCode(builder, x, y, zipCode, color); break;
            case RichTextLayoutContent rich:
                if (rich.IsRtf && rich.ConvertRichText) AppendRtfVector(builder, component, resourcePrefix);
                else AppendText(builder, x, y, width, height, RichTextPlainTextConverter.ToPlainText(rich), color, component.FontSize ?? 10);
                break;
            case TableLayoutContent table: AppendTable(builder, x, y, width, table, color, component); break;
            case ShapeLayoutContent shape: AppendShape(builder, x, y, width, height, shape); break;
            case LineLayoutContent line: builder.Append(LineSvgMarkup.Build(line, x, y, width, height)); break;
            case CheckBoxLayoutContent check when string.IsNullOrEmpty(check.Text):
                builder.Append($"<svg x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\">");
                builder.Append(CheckBoxSymbolSvg.Create(check)).Append("</svg>");
                break;
            case CheckBoxLayoutContent check: AppendCheckBox(builder, x, y, height, check, color); break;
            case PictureLayoutContent picture: AppendPicture(builder, x, y, width, height, picture); break;
            case BarcodeLayoutContent barcode: AppendBarcode(builder, component, barcode, cancellationToken); break;
            case ChartLayoutContent chart: AppendChart(builder, x, y, width, height, chart); break;
            case ContainerLayoutContent or SubreportLayoutContent:
                var children = component.GetChildren();
                builder.Append($"<svg x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" overflow=\"hidden\">");
                for (int i = 0; i < children.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AppendComponent(builder, children[i], $"{resourcePrefix}-{i}", cancellationToken);
                }
                builder.Append("</svg>");
                break;
        }
        if (component.Content is not TableLayoutContent)
            AppendRectangleBorder(builder, x, y, width, height, component.BorderLines, component.BorderColor, component.BorderWidth, "component-border");
    }

    /// <summary>把共享几何给出的线段直接写为可缩放矢量笔画，不额外改变位置和线宽。</summary>
    /// <param name="builder">当前 SVG 文档缓冲区。</param>
    /// <param name="stroke">已转换到像素的笔画。</param>
    /// <param name="cssClass">输出器指定的报表带或表格边线类名。</param>
    private static void AppendStroke(StringBuilder builder, TableBorderStroke stroke, string cssClass)
    {
        builder.Append($"<line class=\"{cssClass}\" x1=\"{N(stroke.X1)}\" y1=\"{N(stroke.Y1)}\" x2=\"{N(stroke.X2)}\" y2=\"{N(stroke.Y2)}\" stroke=\"{C(stroke.Color)}\" stroke-width=\"{N(stroke.Width)}\" stroke-linecap=\"{(stroke.SquareCaps ? "square" : "butt")}\"");
        if (stroke.DashPattern.Count > 0)
            builder.Append($" stroke-dasharray=\"{string.Join(' ', stroke.DashPattern.Select(N))}\" stroke-dashoffset=\"{N(stroke.DashOffset)}\"");
        builder.Append("/>");
    }

    /// <summary>普通组件与表格共用独立四边线段，宽度直接使用模型像素语义。</summary>
    private static void AppendRectangleBorder(StringBuilder builder, double x, double y, double width, double height,
        ReportBorderLines lines, string color, double borderWidth, string cssClass)
    {
        string strokeWidth = N(ReportBorderWidthConverter.NormalizePixels(borderWidth));
        Add(ReportBorderLines.Left, x, y, x, y + height);
        Add(ReportBorderLines.Top, x, y, x + width, y);
        Add(ReportBorderLines.Right, x + width, y, x + width, y + height);
        Add(ReportBorderLines.Bottom, x, y + height, x + width, y + height);
        void Add(ReportBorderLines edge, double x1, double y1, double x2, double y2)
        {
            if (lines.HasFlag(edge)) builder.Append($"<line class=\"{cssClass}\" x1=\"{N(x1)}\" y1=\"{N(y1)}\" x2=\"{N(x2)}\" y2=\"{N(y2)}\" stroke=\"{C(color)}\" stroke-width=\"{strokeWidth}\"/>");
        }
    }

    /// <summary>把多系列柱状、折线或饼图写为真实 SVG 图元，不再退化为标题文本。</summary>
    private static void AppendChart(StringBuilder builder, double x, double y, double width, double height, ChartLayoutContent chart)
    {
        ChartLayoutSeries[] series = (chart.Series.Count > 0 ? chart.Series : chart.Points.Count == 0 ? [] : [new ChartLayoutSeries { Name = chart.Title, Points = chart.Points }])
            .Where(item => item.Points.Count > 0).ToArray();
        builder.Append($"<g class=\"report-chart\"><rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" fill=\"white\" stroke=\"#d0d7de\"/>");
        AppendText(builder, x, y, width, Math.Min(18, height), chart.Title, "#24292f", 10);
        if (series.Length == 0) { AppendText(builder, x, y + 14, width, height - 14, chart.DiagnosticMessage ?? "无图表数据", "#57606a", 9); builder.Append("</g>"); return; }
        double left = x + 8, top = y + 18, plotWidth = Math.Max(1, width - 13), plotHeight = Math.Max(1, height - 24);
        if (chart.Kind == ChartKind.Pie) AppendPieChart(builder, left, top, plotWidth, plotHeight, series[0].Points, doughnut: false);
        else if (chart.Kind == ChartKind.Doughnut) AppendPieChart(builder, left, top, plotWidth, plotHeight, series[0].Points, doughnut: true);
        else if (chart.Kind == ChartKind.Radar) AppendRadarChart(builder, left, top, plotWidth, plotHeight, series);
        else if (chart.Kind == ChartKind.StackedBar) AppendStackedBarChart(builder, left, top, plotWidth, plotHeight, series);
        else if (chart.Kind == ChartKind.HorizontalBar) AppendHorizontalBarChart(builder, left, top, plotWidth, plotHeight, series);
        else
        {
            double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
            ChartLayoutSeries[] areas = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Area).ToArray();
            ChartLayoutSeries[] bars = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Bar).ToArray();
            ChartLayoutSeries[] lines = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Line).ToArray();
            if (areas.Length > 0) AppendAreaChart(builder, left, top, plotWidth, plotHeight, maximum, areas);
            if (bars.Length > 0) AppendBarChart(builder, left, top, plotWidth, plotHeight, maximum, bars);
            if (lines.Length > 0) AppendLineChart(builder, left, top, plotWidth, plotHeight, maximum, lines);
        }
        builder.Append("</g>");
    }

    /// <summary>返回可与笛卡尔坐标轴组合的系列覆盖类型。</summary>
    private static ChartKind GetSeriesKind(ChartLayoutSeries series, ChartKind chartKind) => series.Kind is ChartKind.Bar or ChartKind.Line or ChartKind.Area ? series.Kind.Value : chartKind;

    private static void AppendLineChart(StringBuilder builder, double x, double y, double width, double height, double maximum, IReadOnlyList<ChartLayoutSeries> series)
    {
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
        {
            ChartLayoutSeries item = series[seriesIndex];
            List<(double X, double Y)> points = item.Points.Select((point, index) => (x + index * width / Math.Max(1, item.Points.Count - 1), y + height - Math.Abs(point.Value) / maximum * height)).ToList();
            string color = ChartColor(item, seriesIndex);
            builder.Append($"<polyline points=\"{string.Join(" ", points.Select(point => $"{N(point.X)},{N(point.Y)}"))}\" fill=\"none\" stroke=\"{C(color)}\" stroke-width=\"1.5\"/>");
            if (!string.IsNullOrWhiteSpace(item.MarkerStyle) && !string.Equals(item.MarkerStyle, "None", StringComparison.OrdinalIgnoreCase))
                foreach ((double pointX, double pointY) in points) AppendChartMarker(builder, pointX, pointY, color, item.MarkerStyle);
        }
    }

    private static void AppendBarChart(StringBuilder builder, double x, double y, double width, double height, double maximum, IReadOnlyList<ChartLayoutSeries> series)
    {
        int count = series.Max(item => item.Points.Count); double categoryWidth = width / Math.Max(1, count); double barWidth = Math.Max(.8, (categoryWidth - 2) / series.Count);
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++) for (int pointIndex = 0; pointIndex < series[seriesIndex].Points.Count; pointIndex++)
        {
            double barHeight = Math.Abs(series[seriesIndex].Points[pointIndex].Value) / maximum * height;
            builder.Append($"<rect x=\"{N(x + pointIndex * categoryWidth + 1 + seriesIndex * barWidth)}\" y=\"{N(y + height - barHeight)}\" width=\"{N(Math.Max(.5, barWidth - .5))}\" height=\"{N(barHeight)}\" fill=\"{C(ChartColor(series[seriesIndex], seriesIndex))}\"/>");
        }
    }

    private static void AppendPieChart(StringBuilder builder, double x, double y, double width, double height, IReadOnlyList<ChartLayoutPoint> points, bool doughnut)
    {
        double total = points.Sum(point => Math.Abs(point.Value)); if (total <= 0) return;
        double radius = Math.Min(width, height) / 2, cx = x + width / 2, cy = y + height / 2, start = -Math.PI / 2;
        for (int index = 0; index < points.Count; index++)
        {
            double sweep = Math.Abs(points[index].Value) / total * Math.PI * 2, end = start + sweep;
            double x1 = cx + Math.Cos(start) * radius, y1 = cy + Math.Sin(start) * radius, x2 = cx + Math.Cos(end) * radius, y2 = cy + Math.Sin(end) * radius;
            builder.Append($"<path d=\"M {N(cx)} {N(cy)} L {N(x1)} {N(y1)} A {N(radius)} {N(radius)} 0 {(sweep > Math.PI ? 1 : 0)} 1 {N(x2)} {N(y2)} Z\" fill=\"{C(ChartColor(new ChartLayoutSeries(), index))}\"/>");
            start = end;
        }
        if (doughnut) builder.Append($"<circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(radius * 0.48)}\" fill=\"white\"/>");
    }

    private static void AppendAreaChart(StringBuilder builder, double x, double y, double width, double height, double maximum, IReadOnlyList<ChartLayoutSeries> series)
    {
        for (int s = 0; s < series.Count; s++)
        {
            ChartLayoutSeries item = series[s];
            List<(double X, double Y)> pts = item.Points.Select((point, i) => (item.Points.Count == 1 ? x + width / 2 : x + i * width / (item.Points.Count - 1), y + height - Math.Abs(point.Value) / maximum * height)).ToList();
            string color = C(ChartColor(item, s));
            string lineCoords = string.Join(" ", pts.Select(p => $"{N(p.X)},{N(p.Y)}"));
            builder.Append($"<polygon points=\"{N(pts[0].X)},{N(y + height)} {lineCoords} {N(pts[^1].X)},{N(y + height)}\" fill=\"{color}\" fill-opacity=\"0.28\"/>");
            builder.Append($"<polyline points=\"{lineCoords}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>");
        }
    }

    private static void AppendStackedBarChart(StringBuilder builder, double x, double y, double width, double height, IReadOnlyList<ChartLayoutSeries> series)
    {
        int count = series.Max(item => item.Points.Count);
        double[] totals = new double[count];
        for (int c = 0; c < count; c++) totals[c] = series.Sum(s => c < s.Points.Count ? Math.Abs(s.Points[c].Value) : 0);
        double maximum = Math.Max(1, totals.DefaultIfEmpty(1).Max());
        double categoryWidth = width / Math.Max(1, count);
        double barWidth = Math.Max(1, categoryWidth - 3);
        double[] baseline = new double[count];
        for (int s = 0; s < series.Count; s++)
        {
            string color = C(ChartColor(series[s], s));
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                double h = Math.Abs(series[s].Points[c].Value) / maximum * height;
                builder.Append($"<rect x=\"{N(x + c * categoryWidth + 1.5)}\" y=\"{N(y + height - baseline[c] - h)}\" width=\"{N(barWidth)}\" height=\"{N(h)}\" fill=\"{color}\"/>");
                baseline[c] += h;
            }
        }
    }

    private static void AppendHorizontalBarChart(StringBuilder builder, double x, double y, double width, double height, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        int count = series.Max(item => item.Points.Count);
        double categoryHeight = height / Math.Max(1, count);
        double barHeight = Math.Max(.8, (categoryHeight - 2) / series.Count);
        for (int s = 0; s < series.Count; s++)
        {
            string color = C(ChartColor(series[s], s));
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                double w = Math.Abs(series[s].Points[c].Value) / maximum * width;
                builder.Append($"<rect x=\"{N(x)}\" y=\"{N(y + c * categoryHeight + 1 + s * barHeight)}\" width=\"{N(w)}\" height=\"{N(Math.Max(.5, barHeight - .5))}\" fill=\"{color}\"/>");
            }
        }
    }

    private static void AppendRadarChart(StringBuilder builder, double x, double y, double width, double height, IReadOnlyList<ChartLayoutSeries> series)
    {
        int axes = Math.Max(3, series.Max(item => item.Points.Count));
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        double cx = x + width / 2, cy = y + height / 2, radius = Math.Min(width, height) * 0.44;
        for (int ring = 1; ring <= 3; ring++)
        {
            double r = radius * ring / 3;
            string pts = string.Join(" ", Enumerable.Range(0, axes).Select(i => { double a = -Math.PI / 2 + 2 * Math.PI * i / axes; return $"{N(cx + Math.Cos(a) * r)},{N(cy + Math.Sin(a) * r)}"; }));
            builder.Append($"<polygon points=\"{pts}\" fill=\"none\" stroke=\"#d0d7de\" stroke-width=\"0.6\"/>");
        }
        for (int s = 0; s < series.Count; s++)
        {
            string color = C(ChartColor(series[s], s));
            string pts = string.Join(" ", Enumerable.Range(0, axes).Select(i =>
            {
                double val = i < series[s].Points.Count ? Math.Abs(series[s].Points[i].Value) : 0;
                double r = val / maximum * radius;
                double a = -Math.PI / 2 + 2 * Math.PI * i / axes;
                return $"{N(cx + Math.Cos(a) * r)},{N(cy + Math.Sin(a) * r)}";
            }));
            builder.Append($"<polygon points=\"{pts}\" fill=\"{color}\" fill-opacity=\"0.25\" stroke=\"{color}\" stroke-width=\"1.2\"/>");
        }
    }

    private static void AppendChartMarker(StringBuilder builder, double x, double y, string color, string markerStyle)
    {
        if (string.Equals(markerStyle, "Square", StringComparison.OrdinalIgnoreCase)) builder.Append($"<rect x=\"{N(x - 2)}\" y=\"{N(y - 2)}\" width=\"4\" height=\"4\" fill=\"{C(color)}\"/>");
        else if (string.Equals(markerStyle, "Diamond", StringComparison.OrdinalIgnoreCase)) builder.Append($"<polygon points=\"{N(x)},{N(y - 2.5)} {N(x + 2.5)},{N(y)} {N(x)},{N(y + 2.5)} {N(x - 2.5)},{N(y)}\" fill=\"{C(color)}\"/>");
        else builder.Append($"<circle cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"2\" fill=\"{C(color)}\"/>");
    }

    private static string ChartColor(ChartLayoutSeries series, int index)
    {
        string[] colors = ["#0969da", "#2da44e", "#bf8700", "#cf222e", "#8250df", "#1b7c83"];
        return string.IsNullOrWhiteSpace(series.Color) ? colors[index % colors.Length] : series.Color;
    }

    /// <summary>直接消费布局层邮编笔画，保证 SVG 与 PDF/PNG 使用完全相同的几何。</summary>
    private static void AppendZipCode(StringBuilder builder, double x, double y, ZipCodeLayoutContent content, string color)
    {
        foreach (ZipCodeLayoutStroke stroke in content.Strokes)
        {
            string cssClass = stroke.Kind switch { ZipCodeStrokeKind.Grid => "zipcode-grid", ZipCodeStrokeKind.Marker => "zipcode-marker", _ => "zipcode-digit" };
            string opacity = stroke.Kind == ZipCodeStrokeKind.Grid ? ".38" : "1";
            builder.Append($"<line class=\"{cssClass}\" x1=\"{N(x + Px(stroke.X1))}\" y1=\"{N(y + Px(stroke.Y1))}\" x2=\"{N(x + Px(stroke.X2))}\" y2=\"{N(y + Px(stroke.Y2))}\" stroke=\"{C(color)}\" stroke-width=\"{N(Math.Max(.7, Px(stroke.Width)))}\" opacity=\"{opacity}\"/>");
        }
    }

    private static void AppendText(StringBuilder builder, double x, double y, double width, double height, string text, string color, double size)
    {
        builder.Append($"<text x=\"{N(x + 2)}\" y=\"{N(y + Math.Min(height, size + 4))}\" fill=\"{C(color)}\" font-size=\"{N(size)}\">");
        builder.Append(E(text)); builder.Append("</text>");
    }

    /// <summary>把统一格阵转换为 SVG 矩形和居中文字。</summary>
    private static void AppendCellularText(StringBuilder builder, double x, double y, TextLayoutContent content, string color, double size, LayoutComponent component)
    {
        double stroke = ReportBorderWidthConverter.NormalizePixels(component.BorderWidth);
        string dash = content.CellBorderStyle is ReportBorderStyle.Dash or ReportBorderStyle.Dot or ReportBorderStyle.DashDot or ReportBorderStyle.DashDotDot
            ? $" stroke-dasharray=\"{string.Join(" ", LineDashPattern.FromStyle(content.CellBorderStyle).Select(v => N(v * stroke)))}\"" : "";
        foreach (CellularTextLayoutCell cell in content.Cells)
        {
            double left = x + Px(cell.Bounds.Left), top = y + Px(cell.Bounds.Top), width = Px(cell.Bounds.Width), height = Px(cell.Bounds.Height);
            builder.Append($"<rect class=\"cellular-cell\" x=\"{N(left)}\" y=\"{N(top)}\" width=\"{N(width)}\" height=\"{N(height)}\" fill=\"none\" stroke=\"{C(component.BorderColor)}\" stroke-width=\"{N(stroke)}\"{dash}/>");
            if (!string.IsNullOrEmpty(cell.Text)) builder.Append($"<text x=\"{N(left + width / 2)}\" y=\"{N(top + height / 2)}\" fill=\"{C(color)}\" font-size=\"{N(size)}\" text-anchor=\"middle\" dominant-baseline=\"central\">{E(cell.Text)}</text>");
        }
    }

    private static void AppendTable(StringBuilder builder, double x, double y, double width, TableLayoutContent table, string color, LayoutComponent component)
    {
        IReadOnlyList<double> columnWidths = table.ResolveColumnWidths(width);
        double[] rowTops = new double[table.Rows.Count + 1];
        rowTops[0] = y;
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++) rowTops[rowIndex + 1] = rowTops[rowIndex] + Px(table.Rows[rowIndex].Height);
        HashSet<(int Row, int Column)> occupied = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            int columnIndex = 0;
            foreach (TableLayoutCell cell in table.Rows[rowIndex].Cells)
            {
                while (occupied.Contains((rowIndex, columnIndex))) columnIndex++;
                int columnSpan = Math.Max(1, cell.ColumnSpan);
                int rowSpan = Math.Max(1, cell.RowSpan);
                double left = x + columnWidths.Take(columnIndex).Sum();
                double cellWidth = columnWidths.Skip(columnIndex).Take(columnSpan).Sum();
                double cellHeight = rowTops[Math.Min(table.Rows.Count, rowIndex + rowSpan)] - rowTops[rowIndex];
                LayoutComponent style = TableCellStyleResolver.Resolve(component, cell);
                if (!string.IsNullOrWhiteSpace(style.Background))
                    builder.Append($"<rect class=\"table-cell-background\" x=\"{N(left)}\" y=\"{N(rowTops[rowIndex])}\" width=\"{N(cellWidth)}\" height=\"{N(cellHeight)}\" fill=\"{C(style.Background)}\"/>");
                const double scale = 96 / 25.4;
                foreach (var stroke in TableBorderGeometry.Create(new(left / scale, rowTops[rowIndex] / scale, cellWidth / scale, cellHeight / scale), component, cell, scale))
                    AppendStroke(builder, stroke, "table-cell-border");
                AppendMeasuredText(builder, left, rowTops[rowIndex], cellWidth, cellHeight, cell.Text, style);
                for (int rowOffset = 0; rowOffset < rowSpan; rowOffset++) for (int columnOffset = 0; columnOffset < columnSpan; columnOffset++) occupied.Add((rowIndex + rowOffset, columnIndex + columnOffset));
                columnIndex += columnSpan;
            }
        }
    }

    /// <summary>普通文字与表格共用后端字体测量、多行块对齐和独立SVG裁剪；不拆开Unicode文本元素。</summary>
    private static void AppendMeasuredText(StringBuilder builder, double x, double y, double width, double height, string text, LayoutComponent style)
    {
        TextLayoutContent? options = style.Content as TextLayoutContent;
        bool explicitPadding = options?.Padding is not null;
        if (options?.Padding is { } padding)
        {
            var content = ReportPaddingGeometry.ContentBounds(new(x, y, width, height), padding, 96 / 25.4);
            x = content.Left; y = content.Top; width = content.Width; height = content.Height;
            if (width <= 0 || height <= 0) return;
        }
        double horizontalInset = explicitPadding ? 0 : 2, verticalInset = explicitPadding ? 0 : 1;
        using SKTypeface typeface = SkiaTextStyle.CreateTypeface(style);
        double size = ReportUnitConverter.PointsToPixels(style.FontSize ?? 10);
        using SKPaint paint = new() { Typeface = typeface, TextSize = (float)size };
        float Measure(string candidate) => SkiaShapedTextLine.MeasureWidth(candidate, style, (float)size);
        IReadOnlyList<string> lines = options?.MeasuredLines is { } measuredLines && options.Text == text
            ? measuredLines : MeasuredTextLineBreaker.BreakLines(text, width - 2 * horizontalInset, candidate => Measure(candidate), options?.WordWrap ?? false);
        if (options is { Trimming: not TextTrimming.None })
            lines = lines.Select(line => MeasuredTextLineBreaker.TrimLine(line, width - 2 * horizontalInset, options.Trimming, candidate => Measure(candidate))).ToArray();
        double advance = options?.FixedLineHeight is > 0 ? LayoutUnitConverter.MillimetersToPixels(options.FixedLineHeight)
            : options?.LineHeight is > 0 ? size * options.LineHeight : paint.FontMetrics.Descent - paint.FontMetrics.Ascent;
        double LineAdvance(string line)
        {
            if (options is not { UseFontMetricsLineHeight: true, LineHeight: <= 0, FixedLineHeight: <= 0 }) return advance;
            using var shaped = SkiaShapedTextLine.Create(line, style, (float)size, SKColors.Black);
            return shaped.LineHeight;
        }
        double[] advances = lines.Select(LineAdvance).ToArray();
        double blockHeight = advances.Sum();
        double top = options?.VerticalAlignment switch { TextVerticalAlignment.Center => y + (height - blockHeight) / 2, TextVerticalAlignment.Bottom => y + height - blockHeight - verticalInset, _ => y + verticalInset };
        double textX = options?.HorizontalAlignment switch { TextHorizontalAlignment.Center => x + width / 2, TextHorizontalAlignment.Right => x + width - horizontalInset, _ => x + horizontalInset };
        string anchor = options?.HorizontalAlignment switch { TextHorizontalAlignment.Center => "middle", TextHorizontalAlignment.Right => "end", _ => "start" };
        string baseline = options?.VerticalAlignment switch { TextVerticalAlignment.Center => "central", TextVerticalAlignment.Bottom => "text-after-edge", _ => "hanging" };
        // builder长度在本次串行输出中单调递增，跨对象/页面的裁剪ID不会重用，不依赖静态全局计数。
        string clipId = $"text-clip-{builder.Length}";
        builder.Append($"<defs><clipPath id=\"{clipId}\" clipPathUnits=\"userSpaceOnUse\"><rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\"/></clipPath></defs>");
        bool rotated = options is { Angle: not 0 };
        // 裁剪在未旋转的父组上；直接给带transform的text设clip-path会把裁剪矩形一起旋转。
        if (rotated) builder.Append($"<g clip-path=\"url(#{clipId})\">");
        string positioning = rotated ? $"transform=\"rotate({N(options!.Angle)} {N(x + width / 2)} {N(y + height / 2)})\"" : $"clip-path=\"url(#{clipId})\"";
        string decoration = options is { Underline: true, IsCellular: false } ? " text-decoration=\"underline\"" : string.Empty;
        builder.Append($"<text fill=\"{C(style.Foreground ?? "#000000")}\" font-size=\"{N(size)}\" font-family=\"{E(style.FontFamily ?? "Microsoft YaHei")}\" font-weight=\"{(style.Bold ? "bold" : "normal")}\" font-style=\"{(style.Italic ? "italic" : "normal")}\"{decoration} text-anchor=\"{anchor}\" dominant-baseline=\"{baseline}\" {positioning}>");
        for (int index = 0; index < lines.Count; index++)
        {
            string line = lines[index];
            advance = advances[index];
            double textY = baseline switch { "central" => top + advance / 2, "text-after-edge" => top + advance, _ => top };
            builder.Append($"<tspan x=\"{N(textX)}\" y=\"{N(textY)}\">{E(line)}</tspan>");
            top += advance;
        }
        builder.Append("</text>");
        if (rotated) builder.Append("</g>");
    }

    private static void AppendShape(StringBuilder builder, double x, double y, double width, double height, ShapeLayoutContent shape)
    {
        string fill = shape.FillColor ?? "none";
        if (shape.FillPattern is { } brush)
        {
            var result = ShapeSvgFill.Create(brush, shape.FillColor, LayoutUnitConverter.PixelsToMillimeters(width), LayoutUnitConverter.PixelsToMillimeters(height), builder.Length);
            builder.Append($"<svg x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" viewBox=\"0 0 100 100\" preserveAspectRatio=\"none\" overflow=\"visible\">{result.Definition}");
            fill = result.Paint;
            x = y = 0;
            width = height = 100;
        }
        string common = $"fill=\"{C(fill)}\" stroke=\"{C(shape.StrokeColor)}\" stroke-width=\"{N(ReportUnitConverter.PointsToPixels(Math.Max(.1, shape.StrokeWidth)))}\" vector-effect=\"non-scaling-stroke\"";
        switch (shape.Kind)
        {
            case ShapeKind.Polyline:
            case ShapeKind.Polygon:
                string tag = shape.Kind == ShapeKind.Polygon ? "polygon" : "polyline";
                string points = ShapeGeometry.ToSvgPoints(shape.Points, new LayoutRectangle(x, y, width, height));
                builder.Append($"<{tag} points=\"{points}\" {common}/>");
                break;
            case ShapeKind.Ellipse:
                builder.Append($"<ellipse cx=\"{N(x + width / 2)}\" cy=\"{N(y + height / 2)}\" rx=\"{N(width / 2)}\" ry=\"{N(height / 2)}\" {common}/>");
                break;
            case ShapeKind.Triangle:
                builder.Append($"<polygon points=\"{N(x + width / 2)},{N(y)} {N(x + width)},{N(y + height)} {N(x)},{N(y + height)}\" {common}/>");
                break;
            case ShapeKind.Diamond:
                builder.Append($"<polygon points=\"{N(x + width / 2)},{N(y)} {N(x + width)},{N(y + height / 2)} {N(x + width / 2)},{N(y + height)} {N(x)},{N(y + height / 2)}\" {common}/>");
                break;
            default:
                // 等半径按短边统一夹取，避免SVG分别限制rx/隐式ry后与Skia的圆角变成不同椭圆。
                double radius = shape.Kind == ShapeKind.RoundedRectangle ? Math.Max(0, Math.Min(6, Math.Min(width, height) / 2)) : 0;
                builder.Append($"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" rx=\"{N(radius)}\" {common}/>");
                break;
        }
        if (shape.FillPattern is not null) builder.Append("</svg>");
    }

    private static void AppendCheckBox(StringBuilder builder, double x, double y, double height, CheckBoxLayoutContent check, string color)
    {
        double size = Math.Min(14, height);
        double inset = Math.Min(2, size / 5);
        double symbolSize = Math.Max(0, size - (inset * 2));
        string strokeWidth = N(1.4 * Math.Clamp(check.CheckWidthRatio, .2, 2));
        builder.Append($"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(size)}\" height=\"{N(size)}\" fill=\"none\" stroke=\"{C(check.CheckColor)}\" stroke-width=\"{strokeWidth}\"/>");
        if (CheckBoxSymbolGeometry.IsFilled(check))
        {
            builder.Append($"<rect x=\"{N(x + inset)}\" y=\"{N(y + inset)}\" width=\"{N(symbolSize)}\" height=\"{N(symbolSize)}\" fill=\"{C(check.CheckColor)}\"/>");
        }
        foreach (CheckBoxSymbolLine line in CheckBoxSymbolGeometry.GetLines(check))
        {
            builder.Append($"<line x1=\"{N(x + inset + (line.X1 * symbolSize))}\" y1=\"{N(y + inset + (line.Y1 * symbolSize))}\" x2=\"{N(x + inset + (line.X2 * symbolSize))}\" y2=\"{N(y + inset + (line.Y2 * symbolSize))}\" stroke=\"{C(check.CheckColor)}\" stroke-width=\"{strokeWidth}\"/>");
        }
        builder.Append($"<text x=\"{N(x + size + 3)}\" y=\"{N(y + size - 2)}\" fill=\"{C(color)}\" font-size=\"10\">{E(check.Text)}</text>");
    }

    private static void AppendPicture(StringBuilder builder, double x, double y, double width, double height, PictureLayoutContent picture)
    {
        string effectiveSource = PictureImageProcessor.ApplyTransparentColor(picture.Source, picture.TransparentColor);
        if (!effectiveSource.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            if (picture.ShowErrorImage) AppendText(builder, x, y, width, height, $"▧ {effectiveSource}", "#555", 9);
            return;
        }
        double imageX = x + picture.PaddingLeft;
        double imageY = y + picture.PaddingTop;
        double imageWidth = Math.Max(0, width - picture.PaddingLeft - picture.PaddingRight);
        double imageHeight = Math.Max(0, height - picture.PaddingTop - picture.PaddingBottom);
        if (imageWidth <= 0 || imageHeight <= 0) return;
        string transform = picture.Angle == 0 ? string.Empty : $" transform=\"rotate({picture.Angle} {N(imageX + imageWidth / 2)} {N(imageY + imageHeight / 2)})\"";
        string effects = $" opacity=\"{N(1 - Math.Clamp(picture.Transparency, 0, 1))}\"{(picture.Grayscale ? " style=\"filter:grayscale(1)\"" : string.Empty)}";
        string clipId = $"picture-clip-{builder.Length}";
        string clip = picture.Shape == PictureShape.Rectangle ? string.Empty : $" clip-path=\"url(#{clipId})\"";
        if (picture.Shape != PictureShape.Rectangle)
        {
            builder.Append($"<defs><clipPath id=\"{clipId}\">");
            switch (picture.Shape)
            {
                case PictureShape.RoundRectangle:
                    builder.Append($"<rect x=\"{N(imageX)}\" y=\"{N(imageY)}\" width=\"{N(imageWidth)}\" height=\"{N(imageHeight)}\" rx=\"{N(Math.Min(imageWidth, imageHeight) * .1)}\"/>");
                    break;
                case PictureShape.Ellipse:
                    builder.Append($"<ellipse cx=\"{N(imageX + imageWidth / 2)}\" cy=\"{N(imageY + imageHeight / 2)}\" rx=\"{N(imageWidth / 2)}\" ry=\"{N(imageHeight / 2)}\"/>");
                    break;
                case PictureShape.Triangle:
                    builder.Append($"<polygon points=\"{N(imageX + imageWidth / 2)},{N(imageY)} {N(imageX + imageWidth)},{N(imageY + imageHeight)} {N(imageX)},{N(imageY + imageHeight)}\"/>");
                    break;
                case PictureShape.Diamond:
                    builder.Append($"<polygon points=\"{N(imageX + imageWidth / 2)},{N(imageY)} {N(imageX + imageWidth)},{N(imageY + imageHeight / 2)} {N(imageX + imageWidth / 2)},{N(imageY + imageHeight)} {N(imageX)},{N(imageY + imageHeight / 2)}\"/>");
                    break;
            }
            builder.Append("</clipPath></defs>");
        }
        if (picture.Tile)
        {
            string patternId = $"picture-pattern-{builder.Length}";
            builder.Append($"<defs><pattern id=\"{patternId}\" width=\"25%\" height=\"25%\"><image width=\"100%\" height=\"100%\" href=\"{E(effectiveSource)}\"/></pattern></defs><rect x=\"{N(imageX)}\" y=\"{N(imageY)}\" width=\"{N(imageWidth)}\" height=\"{N(imageHeight)}\" fill=\"url(#{patternId})\"{effects}{clip}{transform}/>");
            return;
        }
        string alignment = picture.ImageAlign switch
        {
            PictureImageAlign.Top_Center => "xMidYMin",
            PictureImageAlign.Top_Right => "xMaxYMin",
            PictureImageAlign.Center_Left => "xMinYMid",
            PictureImageAlign.Center_Center => "xMidYMid",
            PictureImageAlign.Center_Right => "xMaxYMid",
            PictureImageAlign.Bottom_Left => "xMinYMax",
            PictureImageAlign.Bottom_Center => "xMidYMax",
            PictureImageAlign.Bottom_Right => "xMaxYMax",
            _ => "xMinYMin",
        };
        string aspect = picture.SizeMode switch { PictureSizeMode.Stretch => "none", PictureSizeMode.Cover => $"{alignment} slice", _ => $"{alignment} meet" };
        builder.Append($"<image x=\"{N(imageX)}\" y=\"{N(imageY)}\" width=\"{N(imageWidth)}\" height=\"{N(imageHeight)}\" href=\"{E(effectiveSource)}\" preserveAspectRatio=\"{aspect}\"{effects}{clip}{transform}/>");
    }

    private static string StripHtml(string value) => WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(value, "<[^>]+>", string.Empty));
    /// <summary>仅对颜色交换ARGB通道，再沿用原HTML属性转义；文字、字体和资源地址不经过此入口。</summary>
    private static string C(string? value) => E(ReportWebColor.ToCss(value));
    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    private static double Px(double millimeters) => LayoutUnitConverter.MillimetersToPixels(millimeters);
    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

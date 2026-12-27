using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Export.Pdf;

/// <summary>
/// 提供轻量 PDF 写入能力。
/// </summary>
internal static class SimplePdfWriter
{
    /// <summary>
    /// 将布局文档写入 PDF 字节数组。
    /// </summary>
    /// <param name="document">布局文档。</param>
    /// <returns>PDF 字节数组。</returns>
    public static byte[] Write(ReportLayoutDocument document)
    {
        List<string> objects = [];
        List<int> pageObjectNumbers = [];

        foreach (ReportLayoutPage page in document.Pages)
        {
            string stream = BuildPageStream(page);
            int contentObjectNumber = objects.Count + 1;
            objects.Add(CreateStreamObject(stream));

            int pageObjectNumber = objects.Count + 1;
            pageObjectNumbers.Add(pageObjectNumber);
            objects.Add(CreatePageObject(page, contentObjectNumber));
        }

        int pagesObjectNumber = objects.Count + 1;
        objects.Add(CreatePagesObject(pageObjectNumbers));

        int catalogObjectNumber = objects.Count + 1;
        objects.Add($"<< /Type /Catalog /Pages {pagesObjectNumber} 0 R >>");

        return BuildPdf(objects, catalogObjectNumber);
    }

    private static string BuildPageStream(ReportLayoutPage page)
    {
        StringBuilder builder = new();

        foreach (LayoutBand band in page.Bands)
        {
            foreach (LayoutComponent component in band.Components)
            {
                AppendComponent(builder, page, component);
            }
        }

        return builder.ToString();
    }

    private static void AppendComponent(StringBuilder builder, ReportLayoutPage page, LayoutComponent component)
    {
        if (!component.IsVisible)
        {
            return;
        }

        switch (component.Content)
        {
            case TextLayoutContent text:
                AppendText(builder, page, component.Bounds, text.Text);
                break;
            case TableLayoutContent table:
                AppendTable(builder, page, component.Bounds, table);
                break;
            case PictureLayoutContent picture:
                AppendPicturePlaceholder(builder, page, component.Bounds, picture.Source);
                break;
            case BarcodeLayoutContent barcode:
                AppendBarcode(builder, page, component.Bounds, barcode);
                break;
            case ChartLayoutContent chart:
                AppendChart(builder, page, component.Bounds, chart);
                break;
            case SubreportLayoutContent subreport:
                AppendSubreport(builder, page, component.Bounds, subreport);
                break;
            case ContainerLayoutContent container:
                foreach (LayoutComponent child in container.Components)
                {
                    AppendComponent(builder, page, RelocateContainerChild(child, component.Bounds));
                }
                break;
        }
    }

    /// <summary>把容器相对子对象转换为当前页面的绝对坐标，同时保留其布局内容与样式。</summary>
    private static LayoutComponent RelocateContainerChild(LayoutComponent child, LayoutRectangle containerBounds) => new()
    {
        SourceName = child.SourceName,
        ComponentKind = child.ComponentKind,
        Bounds = child.Bounds with { Left = containerBounds.Left + child.Bounds.Left, Top = containerBounds.Top + child.Bounds.Top },
        Content = child.Content,
        IsVisible = child.IsVisible,
        CanBreak = child.CanBreak,
        GrowToBottom = child.GrowToBottom,
        Foreground = child.Foreground,
        Background = child.Background,
        FontFamily = child.FontFamily,
        FontSize = child.FontSize,
        Bold = child.Bold,
        Italic = child.Italic,
        BorderLines = child.BorderLines,
        BorderColor = child.BorderColor,
        BorderWidth = child.BorderWidth,
    };

    private static void AppendText(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, string text)
    {
        double x = ToPoint(bounds.Left);
        double y = ToPdfY(page, bounds.Top + 4);

        builder.Append("BT /F1 10 Tf ");
        builder.Append(FormatNumber(x));
        builder.Append(' ');
        builder.Append(FormatNumber(y));
        builder.Append(" Td (");
        builder.Append(EscapePdfText(text));
        builder.AppendLine(") Tj ET");
    }

    private static void AppendTable(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, TableLayoutContent table)
    {
        double currentTop = bounds.Top;

        foreach (TableLayoutRow row in table.Rows)
        {
            double currentLeft = bounds.Left;
            int cellCount = Math.Max(row.Cells.Count, 1);
            double cellWidth = bounds.Width / cellCount;

            foreach (TableLayoutCell cell in row.Cells)
            {
                LayoutRectangle cellBounds = new(currentLeft, currentTop, cellWidth * Math.Max(cell.ColumnSpan, 1), row.Height);
                AppendRectangle(builder, page, cellBounds);
                AppendText(builder, page, cellBounds with { Left = cellBounds.Left + 1, Top = cellBounds.Top + 1 }, cell.Text);
                currentLeft += cellBounds.Width;
            }

            currentTop += row.Height;
        }
    }

    private static void AppendPicturePlaceholder(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, string source)
    {
        AppendRectangle(builder, page, bounds);
        AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 1 }, source);
    }

    private static void AppendBarcode(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, BarcodeLayoutContent barcode)
    {
        double totalWidth = BarcodeModuleMetrics.GetTotalWidth(barcode);
        AppendRectangle(builder, page, bounds);

        if (barcode.Modules.Count == 0)
        {
            AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 1 }, barcode.DiagnosticMessage ?? barcode.Value);
            return;
        }

        if (barcode.MatrixSize > 0)
        {
            AppendMatrixBarcode(builder, page, bounds, barcode);
            return;
        }

        double textHeight = barcode.ShowText ? 5 : 0;
        double moduleWidth = bounds.Width / totalWidth, position = 0;
        double barHeight = Math.Max(1, bounds.Height - textHeight - 2);

        for (int index = 0; index < barcode.Modules.Count; index++)
        {
            double weight = BarcodeModuleMetrics.GetWidth(barcode, index), left = position; position += weight;
            if (!barcode.Modules[index])
            {
                continue;
            }

            AppendFilledRectangle(builder, page, new LayoutRectangle(bounds.Left + left * moduleWidth, bounds.Top + 1, weight * moduleWidth, barHeight));
        }

        if (barcode.ShowText)
        {
            AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + bounds.Height - textHeight }, barcode.Value);
        }
    }

    private static void AppendMatrixBarcode(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, BarcodeLayoutContent barcode)
    {
        int size = barcode.MatrixSize;
        double squareSize = Math.Min(bounds.Width / size, bounds.Height / barcode.MatrixRows);
        double leftOffset = bounds.Left + ((bounds.Width - (squareSize * size)) / 2);
        double topOffset = bounds.Top + ((bounds.Height - (squareSize * barcode.MatrixRows)) / 2);

        for (int row = 0; row < barcode.MatrixRows; row++)
        {
            for (int column = 0; column < size; column++)
            {
                int index = (row * size) + column;

                if (index >= barcode.Modules.Count || !barcode.Modules[index])
                {
                    continue;
                }

                AppendFilledRectangle(builder, page, new LayoutRectangle(leftOffset + (column * squareSize), topOffset + (row * squareSize), squareSize, squareSize));
            }
        }
    }

    private static void AppendChart(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, ChartLayoutContent chart)
    {
        AppendRectangle(builder, page, bounds);
        AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 1 }, chart.Title);

        if (chart.Points.Count == 0)
        {
            AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 8 }, chart.DiagnosticMessage ?? "无图表数据");
            return;
        }

        switch (chart.Kind)
        {
            case ChartKind.Line:
                AppendLineChart(builder, page, bounds, chart.Points);
                break;
            case ChartKind.Pie:
                AppendPieSummary(builder, page, bounds, chart.Points);
                break;
            default:
                AppendBarChart(builder, page, bounds, chart.Points);
                break;
        }
    }

    private static void AppendBarChart(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, IReadOnlyList<ChartLayoutPoint> points)
    {
        double max = Math.Max(1, points.Max(point => Math.Abs(point.Value)));
        double availableWidth = Math.Max(1, bounds.Width - 6);
        double availableHeight = Math.Max(1, bounds.Height - 10);
        double barWidth = availableWidth / points.Count;

        for (int index = 0; index < points.Count; index++)
        {
            double height = Math.Abs(points[index].Value) / max * availableHeight;
            LayoutRectangle bar = new(bounds.Left + 3 + (index * barWidth), bounds.Top + bounds.Height - height - 2, Math.Max(0.8, barWidth - 1), height);
            AppendFilledRectangle(builder, page, bar);
        }
    }

    private static void AppendLineChart(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, IReadOnlyList<ChartLayoutPoint> points)
    {
        double max = Math.Max(1, points.Max(point => Math.Abs(point.Value)));
        double availableWidth = Math.Max(1, bounds.Width - 6);
        double availableHeight = Math.Max(1, bounds.Height - 10);

        for (int index = 1; index < points.Count; index++)
        {
            double previousX = bounds.Left + 3 + ((index - 1) * availableWidth / Math.Max(1, points.Count - 1));
            double previousY = bounds.Top + bounds.Height - 2 - (Math.Abs(points[index - 1].Value) / max * availableHeight);
            double currentX = bounds.Left + 3 + (index * availableWidth / Math.Max(1, points.Count - 1));
            double currentY = bounds.Top + bounds.Height - 2 - (Math.Abs(points[index].Value) / max * availableHeight);
            AppendLine(builder, page, previousX, previousY, currentX, currentY);
        }
    }

    private static void AppendPieSummary(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, IReadOnlyList<ChartLayoutPoint> points)
    {
        double total = points.Sum(point => Math.Abs(point.Value));
        string summary = total <= 0
            ? "饼图无有效数据"
            : string.Join(" / ", points.Take(4).Select(point => $"{point.Category}:{point.Value:0.##}"));
        AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 8 }, summary);
    }

    private static void AppendSubreport(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds, SubreportLayoutContent subreport)
    {
        AppendRectangle(builder, page, bounds);

        if (subreport.ExpandedComponents.Count > 0)
        {
            foreach (LayoutComponent component in subreport.ExpandedComponents)
            {
                AppendComponent(builder, page, new LayoutComponent
                {
                    SourceName = component.SourceName,
                    ComponentKind = component.ComponentKind,
                    Bounds = component.Bounds with
                    {
                        Left = bounds.Left + component.Bounds.Left,
                        Top = bounds.Top + component.Bounds.Top,
                    },
                    Content = component.Content,
                });
            }

            return;
        }

        AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 1 }, $"子报表: {subreport.TemplateReference}");

        if (!string.IsNullOrWhiteSpace(subreport.DataSourceName))
        {
            AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 7 }, $"数据源: {subreport.DataSourceName}");
        }

        if (!string.IsNullOrWhiteSpace(subreport.DiagnosticMessage))
        {
            AppendText(builder, page, bounds with { Left = bounds.Left + 1, Top = bounds.Top + 13 }, subreport.DiagnosticMessage);
        }
    }

    private static void AppendRectangle(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds)
    {
        double x = ToPoint(bounds.Left);
        double y = ToPdfY(page, bounds.Top + bounds.Height);
        double width = ToPoint(bounds.Width);
        double height = ToPoint(bounds.Height);

        builder.Append(FormatNumber(x));
        builder.Append(' ');
        builder.Append(FormatNumber(y));
        builder.Append(' ');
        builder.Append(FormatNumber(width));
        builder.Append(' ');
        builder.Append(FormatNumber(height));
        builder.AppendLine(" re S");
    }

    private static void AppendFilledRectangle(StringBuilder builder, ReportLayoutPage page, LayoutRectangle bounds)
    {
        double x = ToPoint(bounds.Left);
        double y = ToPdfY(page, bounds.Top + bounds.Height);
        double width = ToPoint(bounds.Width);
        double height = ToPoint(bounds.Height);

        builder.Append(FormatNumber(x));
        builder.Append(' ');
        builder.Append(FormatNumber(y));
        builder.Append(' ');
        builder.Append(FormatNumber(width));
        builder.Append(' ');
        builder.Append(FormatNumber(height));
        builder.AppendLine(" re f");
    }

    private static void AppendLine(StringBuilder builder, ReportLayoutPage page, double left1, double top1, double left2, double top2)
    {
        builder.Append(FormatNumber(ToPoint(left1)));
        builder.Append(' ');
        builder.Append(FormatNumber(ToPdfY(page, top1)));
        builder.Append(" m ");
        builder.Append(FormatNumber(ToPoint(left2)));
        builder.Append(' ');
        builder.Append(FormatNumber(ToPdfY(page, top2)));
        builder.AppendLine(" l S");
    }

    private static string CreateStreamObject(string stream)
    {
        byte[] streamBytes = Encoding.ASCII.GetBytes(stream);

        return $"<< /Length {streamBytes.Length} >>\nstream\n{stream}endstream";
    }

    private static string CreatePageObject(ReportLayoutPage page, int contentObjectNumber)
    {
        double width = ToPoint(page.Width);
        double height = ToPoint(page.Height);

        return $"<< /Type /Page /Parent {{PAGES}} 0 R /MediaBox [0 0 {FormatNumber(width)} {FormatNumber(height)}] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents {contentObjectNumber} 0 R >>";
    }

    private static string CreatePagesObject(IReadOnlyList<int> pageObjectNumbers)
    {
        string kids = string.Join(" ", pageObjectNumbers.Select(number => $"{number} 0 R"));

        return $"<< /Type /Pages /Kids [{kids}] /Count {pageObjectNumbers.Count} >>";
    }

    private static byte[] BuildPdf(List<string> objects, int catalogObjectNumber)
    {
        int pagesObjectNumber = objects.Count - 1;

        for (int index = 0; index < objects.Count; index++)
        {
            objects[index] = objects[index].Replace("{PAGES}", pagesObjectNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        MemoryStream stream = new();
        WriteAscii(stream, "%PDF-1.4\n");
        List<long> offsets = [0];

        for (int index = 0; index < objects.Count; index++)
        {
            offsets.Add(stream.Position);
            WriteAscii(stream, $"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }

        long xrefOffset = stream.Position;
        WriteAscii(stream, $"xref\n0 {objects.Count + 1}\n");
        WriteAscii(stream, "0000000000 65535 f \n");

        foreach (long offset in offsets.Skip(1))
        {
            WriteAscii(stream, $"{offset:0000000000} 00000 n \n");
        }

        WriteAscii(stream, $"trailer\n<< /Size {objects.Count + 1} /Root {catalogObjectNumber} 0 R >>\nstartxref\n{xrefOffset}\n%%EOF");

        return stream.ToArray();
    }

    private static double ToPoint(double millimeters)
    {
        return millimeters / LayoutUnitConverter.MillimetersPerInch * 72;
    }

    private static double ToPdfY(ReportLayoutPage page, double top)
    {
        return ToPoint(page.Height - top);
    }

    private static string FormatNumber(double value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string EscapePdfText(string text)
    {
        return text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
    }

    private static void WriteAscii(Stream stream, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
    }
}

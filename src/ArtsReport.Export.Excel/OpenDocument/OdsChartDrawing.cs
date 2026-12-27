using System.Xml.Linq;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>将布局层图表导出为 ODS 原生图片框（有数据）或原生文本框（无数据诊断），复用统一图表编码器。</summary>
internal static class OdsChartDrawing
{
    /// <summary>构建图表组件对应的 ODF 绘图元素及物理毫米占用范围。</summary>
    internal static OdsDrawing Build(
        LayoutComponent component,
        LayoutRectangle bounds,
        ChartLayoutContent chart,
        OdsStyleCatalog styles,
        OdsImageCatalog images,
        int sheet,
        int order,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)
            || bounds.Left < 0 || bounds.Top < 0 || bounds.Width < .000002 || bounds.Height < .000002)
        {
            throw new ReportRenderingException("ODS图表范围必须为非负有限毫米值，宽高须大于当前毫米精度。");
        }

        if (ChartPngEncoder.TryEncode(chart, bounds.Width, bounds.Height, out byte[] pngBytes))
        {
            OdsImageResource resource = images.ResolveBytes(pngBytes);
            OdsImageFrame frame = new(resource, bounds);
            XElement imageElement = OdsDrawingWriter.Image(frame, styles, sheet, order);
            imageElement.SetAttributeValue(Draw + "name", $"Chart{sheet}_{order + 1}");
            return new OdsDrawing(bounds, imageElement);
        }

        string fallbackText = string.IsNullOrWhiteSpace(chart.Title)
            ? (chart.DiagnosticMessage ?? "无图表数据")
            : $"{chart.Title}：{chart.DiagnosticMessage ?? "无图表数据"}";
        XElement textFrame = OdsDrawingWriter.Geometry(Draw + "frame", bounds, styles.BarcodeText(component, centered: true));
        textFrame.SetAttributeValue(Draw + "name", $"Chart{sheet}_{order + 1}");
        textFrame.SetAttributeValue(Draw + "z-index", order);
        textFrame.SetAttributeValue(Table + "table-background", "false");
        textFrame.Add(new XElement(Draw + "text-box", OdsTextWriter.Paragraph(new() { Text = fallbackText, PreserveText = true }, styles)));
        return new OdsDrawing(bounds, textFrame);
    }
}

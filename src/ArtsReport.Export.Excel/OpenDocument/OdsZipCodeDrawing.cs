using System.Xml.Linq;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>消费布局层邮编矢量笔画，输出为 ODF 原生线段群组。</summary>
internal static class OdsZipCodeDrawing
{
    /// <summary>构建邮编组件的原生矢量线段群组及保守占用范围。</summary>
    internal static OdsDrawing Build(
        LayoutComponent component,
        LayoutRectangle bounds,
        ZipCodeLayoutContent zipCode,
        OdsStyleCatalog styles,
        int sheet,
        int order,
        CancellationToken token)
    {
        if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)
            || bounds.Left < 0 || bounds.Top < 0 || bounds.Width < .000002 || bounds.Height < .000002)
        {
            throw new ReportRenderingException("ODS邮编范围必须为非负有限毫米值，宽高须大于当前毫米精度。");
        }

        string baseColor = !string.IsNullOrWhiteSpace(component.Foreground) && SKColor.TryParse(component.Foreground, out _)
            ? component.Foreground
            : "#000000";
        OdsComponentBorderPlan borders = OdsComponentBorderPlan.Create(component, bounds);
        XElement group = new(Draw + "g",
            new XAttribute(Draw + "name", $"ZipCode{sheet}_{order + 1}"),
            new XAttribute(Draw + "z-index", order),
            new XAttribute(Table + "table-background", "false"),
            new XElement(Svg + "title", zipCode.Text));

        if (component.Background is not null && SKColor.TryParse(component.Background, out _))
        {
            group.Add(OdsDrawingWriter.Geometry(Draw + "rect", bounds, styles.BarcodeBar(component.Background)));
        }

        foreach (ZipCodeLayoutStroke stroke in zipCode.Strokes)
        {
            token.ThrowIfCancellationRequested();
            string strokeColor = stroke.Kind == ZipCodeStrokeKind.Grid ? "#B0B7C0" : baseColor;
            double points = Math.Max(.35, stroke.Width * 72.0 / 25.4);
            string penStyle = styles.LineStroke(strokeColor, points);
            group.Add(new XElement(Draw + "line",
                new XAttribute(Draw + "style-name", penStyle),
                new XAttribute(Svg + "x1", N(bounds.Left + stroke.X1) + "mm"),
                new XAttribute(Svg + "y1", N(bounds.Top + stroke.Y1) + "mm"),
                new XAttribute(Svg + "x2", N(bounds.Left + stroke.X2) + "mm"),
                new XAttribute(Svg + "y2", N(bounds.Top + stroke.Y2) + "mm")));
        }

        borders.AppendTo(group, styles, token);
        return new OdsDrawing(borders.Bounds, group);
    }
}

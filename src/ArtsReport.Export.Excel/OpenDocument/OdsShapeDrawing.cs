using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>将已有五种形状写成原生ODF几何，普通组件装饰和形状专用笔画分别保留。</summary>
internal static class OdsShapeDrawing
{
    /// <summary>生成源顺序群组，按底色、形状、普通边框绘制，并记录包含笔画的保守占用。</summary>
    /// <param name="component">已准备的普通底色和边框。</param>
    /// <param name="bounds">容器偏移后的绝对毫米范围。</param>
    /// <param name="shape">形状种类、独立填色和磅线宽，不修改源快照。</param>
    /// <param name="styles">本次工作簿的共享样式目录。</param>
    /// <param name="sheet">一基工作表序号。</param>
    /// <param name="order">零基混合图层序号。</param>
    /// <param name="token">普通边框物化时检查取消。</param>
    /// <returns>可编辑原生群组及后置原生格重叠检查范围。</returns>
    /// <exception cref="ReportRenderingException">未知种类、非法颜色、尺寸/笔画不能表达或占用溢出。</exception>
    internal static OdsDrawing Build(LayoutComponent component, LayoutRectangle bounds, ShapeLayoutContent shape, OdsStyleCatalog styles, int sheet, int order, CancellationToken token)
    {
        if (!Enum.IsDefined(shape.Kind)) throw new ReportRenderingException("ODS形状种类未定义，不能静默替换为矩形。");
        if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)
            || bounds.Left < 0 || bounds.Top < 0 || bounds.Width < .000002 || bounds.Height < .000002)
            throw new ReportRenderingException("ODS形状范围必须为非负有限毫米值，宽高须能在当前精度下表达。");
        if (!double.IsFinite(shape.StrokeWidth)) throw new ReportRenderingException("ODS形状磅线宽必须为有限值。");
        if (!SKColor.TryParse(shape.StrokeColor, out SKColor stroke)
            || shape.FillColor is not null && !SKColor.TryParse(shape.FillColor, out _)
            || component.Background is not null && !SKColor.TryParse(component.Background, out _))
            throw new ReportRenderingException("ODS形状描边、填色和组件底色必须为有效实体颜色。");
        // 与现有PNG/PDF相同的0.1磅下限；量化后再换算墨迹，保持占用覆盖实际XML。
        double width = Quantized(Math.Max(.1, shape.StrokeWidth));
        OdsComponentBorderPlan borders = OdsComponentBorderPlan.Create(component, bounds);
        LayoutRectangle ink = InkBounds(bounds, shape.Kind, stroke.Alpha == 0 ? 0 : width);
        double left = Math.Min(ink.Left, borders.Bounds.Left), top = Math.Min(ink.Top, borders.Bounds.Top);
        double right = Math.Max(ink.Right, borders.Bounds.Right), bottom = Math.Max(ink.Bottom, borders.Bounds.Bottom);
        if (new[] { left, top, right, bottom, right - left, bottom - top }.Any(value => !double.IsFinite(value)))
            throw new ReportRenderingException("ODS形状笔画占用范围溢出。");
        XElement group = new(Draw + "g", new XAttribute(Draw + "name", $"Shape{sheet}_{order + 1}"),
            new XAttribute(Draw + "z-index", order), new XAttribute(Table + "table-background", "false"));
        if (component.Background is not null) group.Add(OdsDrawingWriter.Geometry(Draw + "rect", bounds, styles.BarcodeBar(component.Background)));
        string name = shape.Kind switch
        {
            ShapeKind.Ellipse => "ellipse",
            ShapeKind.Triangle or ShapeKind.Diamond or ShapeKind.Polygon => "polygon",
            ShapeKind.Polyline => "polyline",
            _ => "rect"
        };
        XElement element = OdsDrawingWriter.Geometry(Draw + name, bounds, styles.Shape(shape, width));
        if (shape.Kind is ShapeKind.Polygon or ShapeKind.Polyline)
        {
            ShapeGeometry.Validate(shape.Kind, shape.Points);
            Common.OfficeShapeGeometry.SetOdfPoints(element, shape.Points);
        }
        if (shape.Kind == ShapeKind.RoundedRectangle)
            element.Add(new XAttribute(Draw + "corner-radius", N(Math.Min(6 * LayoutUnitConverter.MillimetersPerInch / ReportUnitConverter.PixelsPerInch, Math.Min(bounds.Width, bounds.Height) / 2)) + "mm"));
        if (shape.Kind is ShapeKind.Triangle or ShapeKind.Diamond)
            element.Add(new XAttribute(Svg + "viewBox", "0 0 1000 1000"), new XAttribute(Draw + "points", shape.Kind == ShapeKind.Triangle
                ? "500,0 1000,1000 0,1000" : "500,0 1000,500 500,1000 0,500"));
        group.Add(element); borders.AppendTo(group, styles, token);
        return new(new(left, top, right - left, bottom - top), group);
    }

    /// <summary>只为原生格层序计算保守笔画范围；多边形按无限理想miter上界覆盖，不假设客户端的斜接限制。</summary>
    /// <param name="bounds">原组件范围。</param><param name="kind">已验证种类。</param><param name="points">已量化的可见笔画磅宽，零表示全透明。</param>
    /// <returns>包含原框和实际写出框的毫米范围；尖角处可能比真实墨迹更保守。</returns>
    private static LayoutRectangle InkBounds(LayoutRectangle bounds, ShapeKind kind, double points)
    {
        double x = Quantized(bounds.Left), y = Quantized(bounds.Top), width = Quantized(bounds.Width), height = Quantized(bounds.Height);
        double stroke = points * (LayoutUnitConverter.MillimetersPerInch / ReportUnitConverter.PointsPerInch);
        // 这两个固定多边形的顶角miter长度随长短边比增长。使用更大的全向上界，宁可拒绝额外后置原生格，不静默颠倒层序。
        double margin = kind is ShapeKind.Triangle or ShapeKind.Diamond ? stroke * ((width + height) / Math.Min(width, height)) : stroke / 2;
        double left = Math.Min(bounds.Left, x - margin), top = Math.Min(bounds.Top, y - margin);
        double right = Math.Max(bounds.Right, x + width + margin), bottom = Math.Max(bounds.Bottom, y + height + margin);
        return new(left, top, right - left, bottom - top);
    }

    /// <summary>使用XML同一精度计算物理占用，防止浮点舍入遗漏笔画。</summary>
    private static double Quantized(double value) => double.Parse(N(value), CultureInfo.InvariantCulture);
}

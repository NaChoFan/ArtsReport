using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>常规形状沿用原生 ShapeObject，折线、多边形写出含实际位置的 PolyPoints_v2。</summary>
    /// <param name="shape">模板形状，顶点为组件内部百分数。</param>
    /// <returns>待上层补写通用外观与位置的元素。</returns>
    private static XElement CreateShapeElement(ShapeObject shape)
    {
        string name = shape.Kind switch
        {
            ShapeKind.Polyline => "PolyLineObject",
            ShapeKind.Polygon => "PolygonObject",
            _ => "ShapeObject"
        };
        XElement element = new(name, new XAttribute("Border.Color", shape.StrokeColor),
            new XAttribute("Border.Width", FormatStrokePixelWidth(shape.StrokeWidth)));
        if (shape.Kind != ShapeKind.Polyline) WriteShapeBrush(element, shape);
        if (name == "ShapeObject") element.SetAttributeValue("Shape", MapShapeName(shape.Kind));
        else
        {
            ShapeGeometry.Validate(shape.Kind, shape.Points);
            // 与 AddCommonAttributes 最终写出的三位小数视口一致，避免小组件的边缘顶点在重开时超出 100%。
            double width = Coordinate(FormatNumber(ToFastReportUnits(shape.Width)));
            double height = Coordinate(FormatNumber(ToFastReportUnits(shape.Height)));
            if (width <= 0 || height <= 0)
                throw new ReportTemplateSerializationException($"FRX_SHAPE_POINTS_INVALID：{shape.Name} 的视口小于模板可保存尺寸。");
            element.SetAttributeValue("PolyPoints_v2", FormatVertices(shape.Points, width, height));
            element.SetAttributeValue("CenterX", 0);
            element.SetAttributeValue("CenterY", 0);
        }
        return element;
    }

    /// <summary>仅解析已支持的双色填充。保留渐变方向、终色焦点和对比度，首色沿用形状填充色。</summary>
    private static void ReadShapeBrush(XElement element, ShapeObject shape)
    {
        ShapeFillPatternKind? kind = GetString(element, "Fill") switch
        {
            "LinearGradient" => ShapeFillPatternKind.LinearGradient,
            "PathGradient" when GetString(element, "Fill.Style") is null or "Elliptic" => ShapeFillPatternKind.PathGradient,
            "Hatch" when GetString(element, "Fill.Style") == "BackwardDiagonal" => ShapeFillPatternKind.BackwardDiagonal,
            "Hatch" when GetString(element, "Fill.Style") == "ForwardDiagonal" => ShapeFillPatternKind.ForwardDiagonal,
            _ => null,
        };
        if (kind is null) return;
        var (_, first, second) = ShapeBrushAttributes(kind.Value);
        shape.FillColor = NormalizeColor(GetString(element, first), "#000000");
        shape.FillPattern = new ShapeFillPattern
        {
            Kind = kind.Value,
            EndColor = NormalizeColor(GetString(element, second), "#FFFFFF")!,
            Angle = GetDouble(element, "Fill.Angle", 0),
            Focus = GetDouble(element, "Fill.Focus", 1),
            Contrast = GetDouble(element, "Fill.Contrast", 1),
        };
    }

    /// <summary>将原生填充类别与其两个颜色属性配对，避免维护时交换前景和底色。</summary>
    private static (string Mode, string First, string Second) ShapeBrushAttributes(ShapeFillPatternKind kind) => kind switch
    {
        ShapeFillPatternKind.PathGradient => ("PathGradient", "Fill.CenterColor", "Fill.EdgeColor"),
        ShapeFillPatternKind.LinearGradient => ("LinearGradient", "Fill.StartColor", "Fill.EndColor"),
        _ => ("Hatch", "Fill.ForeColor", "Fill.BackColor"),
    };

    /// <summary>将形状专用画刷写回原生属性，单色填充和透明留用原路径。</summary>
    private static void WriteShapeBrush(XElement element, ShapeObject shape)
    {
        if (shape.FillPattern is not { } brush)
        {
            AddAttribute(element, "Fill", shape.FillColor);
            return;
        }
        var (mode, first, second) = ShapeBrushAttributes(brush.Kind);
        element.SetAttributeValue("Fill", mode);
        element.SetAttributeValue(first, shape.FillColor ?? "#000000");
        element.SetAttributeValue(second, brush.EndColor);
        if (brush.Kind == ShapeFillPatternKind.LinearGradient)
        {
            element.SetAttributeValue("Fill.Angle", brush.Angle);
            element.SetAttributeValue("Fill.Focus", brush.Focus);
            element.SetAttributeValue("Fill.Contrast", brush.Contrast);
        }
        else element.SetAttributeValue("Fill.Style", brush.Kind == ShapeFillPatternKind.PathGradient ? "Elliptic" : brush.Kind.ToString());
    }

    /// <summary>在指定视口内保存全部相邻点，快照使用 100 × 100 视口，不丢失组件百分比。</summary>
    /// <param name="points">按连线顺序存放的有效顶点。</param>
    /// <param name="width">视口宽度。</param>
    /// <param name="height">视口高度。</param>
    /// <returns>原生斜线分隔坐标，竖线分隔顶点。</returns>
    private static string FormatVertices(IEnumerable<ShapePoint> points, double width, double height) =>
        string.Join("|", points.Select(p => FormattableString.Invariant($"{p.X * (width / 100):R}/{p.Y * (height / 100):R}")));

    /// <summary>将原生像素位置及中心偏移转换为百分数，兼容早期反斜线分隔记录和自有准备快照。</summary>
    /// <param name="element">带有原始对象名及顶点属性的节点。</param>
    /// <param name="shape">已经完成通用属性读取的目标形状。</param>
    /// <exception cref="ReportTemplateSerializationException">坐标或控制柄无效、点数越界或点表缺失。</exception>
    private static void ReadVertices(XElement element, ShapeObject shape)
    {
        bool snapshot = element.Attribute("ArtsReport.ShapePoints") is not null;
        string? raw = (string?)element.Attribute("ArtsReport.ShapePoints") ?? (string?)element.Attribute("PolyPoints_v2");
        bool legacy = raw is null;
        raw ??= (string?)element.Attribute("PolyPoints");
        try
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > ShapeGeometry.MaximumPoints * 64)
                throw new InvalidDataException("顶点表缺失或过长。");
            double width = snapshot ? 100 : Coordinate((string?)element.Attribute("Width") ?? "0");
            double height = snapshot ? 100 : Coordinate((string?)element.Attribute("Height") ?? "0");
            double dx = snapshot ? 0 : Coordinate((string?)element.Attribute("CenterX") ?? "0");
            double dy = snapshot ? 0 : Coordinate((string?)element.Attribute("CenterY") ?? "0");
            if (width <= 0 || height <= 0) throw new InvalidDataException("折线或多边形需要正的 Width 和 Height。");
            if (!legacy && !snapshot && (raw.Contains("/L/", StringComparison.Ordinal) || raw.Contains("/R/", StringComparison.Ordinal)))
            {
                ReadCurveVertices(raw, shape, (width, height), (dx, dy));
            }
            else
            {
                foreach (string item in raw.Split('|', ShapeGeometry.MaximumPoints + 1))
                {
                    string[] fields = item.Split(legacy ? '\\' : '/', 4);
                    if (fields.Length != (legacy ? 3 : 2)) throw new InvalidDataException("缺少顶点坐标或顶点格式不受支持。");
                    shape.Points.Add(new ShapePoint
                    {
                        X = Percentage(Coordinate(fields[0]) + dx, width),
                        Y = Percentage(Coordinate(fields[1]) + dy, height)
                    });
                }
            }
            ShapeGeometry.Validate(shape.Kind, shape.Points);
        }
        catch (InvalidDataException error)
        {
            throw new ReportTemplateSerializationException($"FRX_SHAPE_POINTS_INVALID：{element.Name.LocalName}[{shape.Name}] 顶点错误，{error.Message}", error);
        }
    }

    /// <summary>读取使用小数点或小数逗号的单一坐标值，不接受 NaN 和无穷大。</summary>
    /// <param name="text">原生坐标或组件尺寸。</param>
    /// <returns>有限数值。</returns>
    /// <exception cref="InvalidDataException">数值格式错误或为非有限值。</exception>
    private static double Coordinate(string text) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
            ? number : throw new InvalidDataException("坐标必须是有限数字。");

    /// <summary>将原生坐标换算为百分数，仅修正边界处的原生浮点舍入，明显越界留给共享校验。</summary>
    /// <param name="value">已经加入中心偏移的相对坐标。</param>
    /// <param name="size">正数视口尺寸。</param>
    /// <returns>组件内位置的百分数。</returns>
    private static double Percentage(double value, double size)
    {
        double result = value / (size / 100);
        return result is >= -0.001 and <= 100.001 ? Math.Clamp(result, 0, 100) : result;
    }
}

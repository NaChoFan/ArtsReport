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
        if (shape.Kind != ShapeKind.Polyline) AddAttribute(element, "Fill", shape.FillColor);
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
    /// <exception cref="ReportTemplateSerializationException">坐标无效、点数越界、点表缺失或包含未支持的贝塞尔控制柄。</exception>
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
            foreach (string item in raw.Split('|', ShapeGeometry.MaximumPoints + 1))
            {
                string[] fields = item.Split(legacy ? '\\' : '/', 4);
                if (fields.Length != (legacy ? 3 : 2)) throw new InvalidDataException("仅支持直线段，不能省略坐标或使用曲线控制柄。");
                shape.Points.Add(new ShapePoint
                {
                    X = Percentage(Coordinate(fields[0]) + dx, width),
                    Y = Percentage(Coordinate(fields[1]) + dy, height)
                });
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

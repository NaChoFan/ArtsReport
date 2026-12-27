using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Export.Common;

/// <summary>在 Office 文档中以可编辑的自定义路径保存相对顶点，不使多边形退化为预设矩形。</summary>
internal static class OfficeShapeGeometry
{
    private const int Scale = 1000000;

    /// <summary>生成 Open XML 的路径几何，显式区分不填充的折线和闭合多边形。</summary>
    /// <param name="kind">开放或闭合路径。</param>
    /// <param name="points">按绘制顺序保存的百分比坐标。</param>
    /// <returns>可附加到任意形状属性的自定义几何节点。</returns>
    internal static XElement Drawing(ShapeKind kind, IReadOnlyList<ShapePoint> points)
    {
        ShapeGeometry.Validate(kind, points);
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement path = new(a + "path", new XAttribute("w", Scale), new XAttribute("h", Scale),
            new XAttribute("fill", kind == ShapeKind.Polygon ? "norm" : "none"));
        for (int i = 0; i < points.Count; i++)
        {
            XElement point = new(a + "pt", new XAttribute("x", Position(points[i].X)), new XAttribute("y", Position(points[i].Y)));
            path.Add(new XElement(a + (i == 0 ? "moveTo" : "lnTo"), point));
        }
        if (kind == ShapeKind.Polygon) path.Add(new XElement(a + "close"));
        return new XElement(a + "custGeom", new XElement(a + "avLst"), new XElement(a + "gdLst"),
            new XElement(a + "ahLst"), new XElement(a + "cxnLst"), new XElement(a + "pathLst", path));
    }

    /// <summary>将相同的整数视口写入原生 ODF 多边形或折线元素。</summary>
    /// <param name="element">已有位置、样式和大小的绘图节点。</param>
    /// <param name="points">百分比顶点。</param>
    internal static void SetOdfPoints(XElement element, IReadOnlyList<ShapePoint> points)
    {
        XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        element.SetAttributeValue(svg + "viewBox", FormattableString.Invariant($"0 0 {Scale} {Scale}"));
        element.SetAttributeValue(draw + "points", string.Join(" ", points.Select(point =>
            FormattableString.Invariant($"{Position(point.X)},{Position(point.Y)}"))));
    }

    /// <summary>将百分比换成文档支持的整数坐标，精度为万分之一百分点。</summary>
    /// <param name="percentage">组件内的对应位置。</param>
    /// <returns>相对于统一视口的整数。</returns>
    private static int Position(double percentage) => (int)Math.Round(percentage * (Scale / 100));
}

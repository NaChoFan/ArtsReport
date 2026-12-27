using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>共享折线和多边形的顶点约束与相对坐标转换，供模板、设计器和矢量输出使用。</summary>
public static class ShapeGeometry
{
    /// <summary>单个图形允许的最大顶点数，限制异常输入引起的几何开销。</summary>
    public const int MaximumPoints = 4096;

    /// <summary>检查自定义折线或多边形的顶点数量及坐标，基础几何无需顶点。</summary>
    /// <param name="kind">目标几何类型。</param>
    /// <param name="points">从左上角计量的百分比顶点。</param>
    /// <exception cref="InvalidDataException">缺少顶点、点数不足、超出预算或坐标越界。</exception>
    public static void Validate(ShapeKind kind, IReadOnlyList<ShapePoint>? points)
    {
        if (kind is not (ShapeKind.Polyline or ShapeKind.Polygon)) return;
        int minimum = kind == ShapeKind.Polygon ? 3 : 2;
        if (points is null || points.Count < minimum || points.Count > MaximumPoints)
            throw new InvalidDataException($"图形 {kind} 的顶点数应为 {minimum} 至 {MaximumPoints}。");
        foreach (ShapePoint point in points)
        {
            if (point is null || !double.IsFinite(point.X) || !double.IsFinite(point.Y)
                || point.X is < 0 or > 100 || point.Y is < 0 or > 100)
                throw new InvalidDataException("折线和多边形的顶点坐标必须是 0 至 100 的有限百分数。");
        }
    }

    /// <summary>将百分比坐标转换为指定视口内的 SVG 点串，始终使用小数点，不依赖宿主区域设置。</summary>
    /// <param name="points">按连线顺序保存的顶点。</param>
    /// <param name="bounds">以输出坐标单位表示的视口，默认使用 100 × 100 的视口。</param>
    /// <returns>用空格分隔的 x,y 坐标对。</returns>
    public static string ToSvgPoints(IReadOnlyList<ShapePoint> points, LayoutRectangle? bounds = null)
    {
        LayoutRectangle view = bounds ?? new(0, 0, 100, 100);
        return string.Join(" ", points.Select(p => FormattableString.Invariant(
            $"{view.Left + p.X * view.Width / 100:R},{view.Top + p.Y * view.Height / 100:R}")));
    }
}

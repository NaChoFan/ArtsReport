using ArtsReport.Core;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>在位图像素或 PDF 磅坐标下生成相同几何，避免两个输出入口对开闭路径理解不同。</summary>
internal static class SkiaShapePath
{
    /// <summary>将百分比顶点换算到目标视口。折线保持开放，多边形自动闭合。</summary>
    /// <param name="bounds">输出坐标范围。</param>
    /// <param name="shape">冻结后的模板绘图数据。</param>
    /// <param name="radius">按输出单位换算的基础圆角矩形半径。</param>
    /// <returns>需要由调用方释放的 Skia 路径。</returns>
    internal static SKPath Create(SKRect bounds, ShapeLayoutContent shape, float radius)
    {
        ShapeGeometry.Validate(shape.Kind, shape.Points);
        SKPath path = new();
        switch (shape.Kind)
        {
            case ShapeKind.Polygon:
            case ShapeKind.Polyline:
                for (int i = 0; i < shape.Points.Count; i++)
                {
                    ShapePoint point = shape.Points[i];
                    float x = bounds.Left + (float)(bounds.Width * point.X / 100);
                    float y = bounds.Top + (float)(bounds.Height * point.Y / 100);
                    if (i == 0) path.MoveTo(x, y);
                    else path.LineTo(x, y);
                }
                if (shape.Kind == ShapeKind.Polygon) path.Close();
                break;
            case ShapeKind.RoundedRectangle:
                path.AddRoundRect(bounds, radius, radius);
                break;
            case ShapeKind.Ellipse:
                path.AddOval(bounds);
                break;
            case ShapeKind.Triangle:
                path.MoveTo(bounds.MidX, bounds.Top);
                path.LineTo(bounds.Right, bounds.Bottom);
                path.LineTo(bounds.Left, bounds.Bottom);
                path.Close();
                break;
            case ShapeKind.Diamond:
                path.MoveTo(bounds.MidX, bounds.Top);
                path.LineTo(bounds.Right, bounds.MidY);
                path.LineTo(bounds.MidX, bounds.Bottom);
                path.LineTo(bounds.Left, bounds.MidY);
                path.Close();
                break;
            default:
                path.AddRect(bounds);
                break;
        }
        return path;
    }
}

using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>统一转换打印后端的路径指令，确保各设备使用相同的曲线和字形轮廓。</summary>
internal static class PrintPath
{
    /// <summary>遍历原始轮廓，保留子路径和闭合指令，将二次曲线升阶为三次贝塞尔曲线。</summary>
    internal static void Visit(SKPath path, Action<SKPoint> move, Action<SKPoint> line,
        Action<SKPoint, SKPoint, SKPoint> cubic, Action close)
    {
        using var iterator = path.CreateRawIterator();
        SKPoint[] points = new SKPoint[4];
        while (true)
        {
            switch (iterator.Next(points))
            {
                case SKPathVerb.Move: move(points[0]); break;
                case SKPathVerb.Line: line(points[1]); break;
                case SKPathVerb.Quad: Quadratic(points[0], points[1], points[2]); break;
                case SKPathVerb.Conic:
                    // 圆弧为带权二次曲线，先由 Skia 细分为八段普通二次曲线。
                    var arc = SKPath.ConvertConicToQuads(points[0], points[1], points[2], iterator.ConicWeight(), 3);
                    for (int i = 0; i + 2 < arc.Length; i += 2) Quadratic(arc[i], arc[i + 1], arc[i + 2]);
                    break;
                case SKPathVerb.Cubic: cubic(points[1], points[2], points[3]); break;
                case SKPathVerb.Close: close(); break;
                case SKPathVerb.Done: return;
                default: throw new NotSupportedException("打印路径包含未知指令。");
            }
        }

        void Quadratic(SKPoint start, SKPoint control, SKPoint end) => cubic(
            new((start.X + 2 * control.X) / 3, (start.Y + 2 * control.Y) / 3),
            new((end.X + 2 * control.X) / 3, (end.Y + 2 * control.Y) / 3), end);
    }
}

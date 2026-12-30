using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>把原生 PolyPoints_v2 的曲线段细分成可编辑顶点。原视口、已给出的中心和无控制柄的直线段均保持不变。</summary>
    /// <param name="raw">以竖线分隔的锚点，L/R 是入、出控制柄相对于锚点的位移。</param>
    /// <param name="shape">已读取外观的目标形状，接收百分比坐标。</param>
    /// <param name="size">原生组件的正宽高，单位为 FRX 像素。</param>
    /// <param name="center">原生顶点坐标原点相对于左上角的偏移。</param>
    /// <exception cref="InvalidDataException">输入或展开的顶点超限、缺少坐标、控制柄损坏。</exception>
    private static void ReadCurveVertices(string raw, ShapeObject shape, (double Width, double Height) size, (double X, double Y) center)
    {
        string[] items = raw.Split('|', ShapeGeometry.MaximumPoints + 1);
        bool closed = shape.Kind == ShapeKind.Polygon;
        if (items.Length < (closed ? 3 : 2) || items.Length > ShapeGeometry.MaximumPoints)
            throw new InvalidDataException("曲线锚点数量不符合形状限制。");
        var points = Array.ConvertAll(items, ParseCurveVertex);
        if (!closed && (points[0].Left != null || points[^1].Right != null))
            throw new InvalidDataException("开放折线的起点入柄或终点出柄没有对应线段。");

        AddCurveVertex(shape, points[0].Point, size, center);
        for (int i = 1; i < points.Length + (closed ? 1 : 0); i++)
        {
            var from = points[i - 1];
            var to = points[i % points.Length];
            var a = from.Point;
            var d = to.Point;
            if (from.Right is not null || to.Left is not null)
            {
                // 单侧缺省时，在该端向另一端三分之一处补控制点。多边形闭合段也要处理末点出柄、首点入柄。
                (double X, double Y) b = from.Right ?? (a.X + (d.X - a.X) / 3, a.Y + (d.Y - a.Y) / 3);
                (double X, double Y) c = to.Left ?? (d.X + (a.X - d.X) / 3, d.Y + (a.Y - d.Y) / 3);
                int steps = Math.Max(CurveSteps(a.X, b.X, c.X, d.X), CurveSteps(a.Y, b.Y, c.Y, d.Y));
                for (int step = 1; step < steps; step++)
                {
                    double t = (double)step / steps, u = 1 - t;
                    double p = u * u * u, q = 3 * u * u * t, r = 3 * u * t * t, s = t * t * t;
                    AddCurveVertex(shape, (p * a.X + q * b.X + r * c.X + s * d.X, p * a.Y + q * b.Y + r * c.Y + s * d.Y), size, center);
                }
            }
            if (i < points.Length) AddCurveVertex(shape, d, size, center);
        }
    }

    /// <summary>保留原锚点精度，中心偏移仅在输出前应用一次，超限即停止细分。</summary>
    /// <param name="shape">接收相对顶点的形状。</param>
    /// <param name="point">尚未平移的原生点。</param>
    /// <param name="size">原生像素视口宽高。</param>
    /// <param name="center">视口左上角到本地原点的偏移。</param>
    private static void AddCurveVertex(ShapeObject shape, (double X, double Y) point, (double Width, double Height) size, (double X, double Y) center)
    {
        if (shape.Points.Count >= ShapeGeometry.MaximumPoints) throw new InvalidDataException("曲线细分超过顶点上限。");
        shape.Points.Add(new ShapePoint { X = Percentage(point.X + center.X, size.Width), Y = Percentage(point.Y + center.Y, size.Height) });
    }

    /// <summary>将单个顶点后零到两组控制柄转换为同一坐标系的绝对控制点，不允许重复方向或未识别字段。</summary>
    /// <param name="item">原生斜线分隔的顶点记录。</param>
    /// <returns>锚点及其可选入、出控制点。</returns>
    private static ((double X, double Y) Point, (double X, double Y)? Left, (double X, double Y)? Right) ParseCurveVertex(string item)
    {
        string[] fields = item.Split('/', 9);
        if (fields.Length is not (2 or 5 or 8)) throw new InvalidDataException("曲线顶点或控制柄坐标缺失。");
        double x = Coordinate(fields[0]), y = Coordinate(fields[1]);
        (double, double)? left = null, right = null;
        for (int i = 2; i < fields.Length; i += 3)
        {
            var handle = (x + Coordinate(fields[i + 1]), y + Coordinate(fields[i + 2]));
            switch (fields[i])
            {
                case "L" when left is null: left = handle; break;
                case "R" when right is null: right = handle; break;
                default: throw new InvalidDataException("控制柄方向必须为不重复的 L 或 R。");
            }
        }
        return ((x, y), left, right);
    }

    /// <summary>用三次曲线二阶导数的上界限制每个坐标的线性插值误差，目标误差不超过 0.2 个原生像素。</summary>
    /// <param name="a">起点分量。</param>
    /// <param name="b">起点出柄分量。</param>
    /// <param name="c">终点入柄分量。</param>
    /// <param name="d">终点分量。</param>
    /// <returns>含中点的偶数细分段数。</returns>
    private static int CurveSteps(double a, double b, double c, double d)
    {
        double secondDerivative = 6 * Math.Max(Math.Abs(a - 2 * b + c), Math.Abs(b - 2 * c + d));
        double steps = Math.Sqrt(secondDerivative / (8 * 0.2));
        if (!double.IsFinite(steps) || steps > ShapeGeometry.MaximumPoints) throw new InvalidDataException("曲线控制柄范围超限。");
        return Math.Max(2, 2 * (int)Math.Ceiling(steps / 2));
    }
}

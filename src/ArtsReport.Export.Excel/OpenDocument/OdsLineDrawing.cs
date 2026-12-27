using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>消费共享端点和规范虚线，生成原生线段及两端轮廓路径，不栅格化或压缩不等间隙。</summary>
internal static class OdsLineDrawing
{
    private const int MaximumSegments = 65536;

    /// <summary>按普通底色、专用线条/线帽、普通边框顺序创建源图层，保守记录完整组件和墨迹占用。</summary>
    /// <param name="component">已准备的普通组件外观。</param><param name="bounds">偏移后的毫米框，允许水平/垂直/点状零尺寸。</param>
    /// <param name="line">已准备、规范的专用磅笔画、节奏和装饰。</param><param name="styles">本工作簿样式目录。</param>
    /// <param name="sheet">一基工作表序号。</param><param name="order">零基混合图层序号。</param><param name="token">每段线条及普通边框之间检查取消。</param>
    /// <returns>原生群组和供后置原生格检查的毫米占用。</returns>
    /// <exception cref="ReportRenderingException">颜色、几何、线帽或节奏不合法，精度不足、墨迹溢出或线段超限。</exception>
    internal static OdsDrawing Build(LayoutComponent component, LayoutRectangle bounds, LineLayoutContent line, OdsStyleCatalog styles, int sheet, int order, CancellationToken token)
    {
        Validate(component, bounds, line);
        double points = Math.Max(.1, line.StrokeWidth), factor = LayoutUnitConverter.MillimetersPerInch / ReportUnitConverter.PointsPerInch;
        OdsLinePen pen = new(styles.LineStroke(line.Color, points), points * factor, Quantized(points) * factor, SKColor.Parse(line.Color).Alpha != 0);
        OdsComponentBorderPlan borders = OdsComponentBorderPlan.Create(component, bounds);
        XElement group = new(Draw + "g", new XAttribute(Draw + "name", $"Line{sheet}_{order + 1}"),
            new XAttribute(Draw + "z-index", order), new XAttribute(Table + "table-background", "false"));
        if (component.Background is not null) group.Add(OdsDrawingWriter.Geometry(Draw + "rect", bounds, styles.BarcodeBar(component.Background)));
        (double nx1, double ny1, double nx2, double ny2) = LineDrawingGeometry.GetEndpoints(line, bounds.Width, bounds.Height);
        (double X, double Y) start = (bounds.Left + nx1 * bounds.Width, bounds.Top + ny1 * bounds.Height), end = (bounds.Left + nx2 * bounds.Width, bounds.Top + ny2 * bounds.Height);
        LayoutRectangle ink = Union(borders.Bounds, AppendBody(group, line, start, end, pen, token));
        double angle = Math.Atan2(end.Y - start.Y, end.X - start.X);
        foreach (var item in new[] { (Cap: line.StartCap, At: (start.X, start.Y, angle)), (Cap: line.EndCap, At: (end.X, end.Y, angle + Math.PI)) })
        {
            token.ThrowIfCancellationRequested(); if (item.Cap.Style == LineCapStyle.None) continue;
            (XElement element, LayoutRectangle capInk) = Cap(item.Cap, item.At, pen);
            group.Add(element); if (pen.IsVisible) ink = Union(ink, capInk);
        }
        borders.AppendTo(group, styles, token);
        if (new[] { ink.Left, ink.Top, ink.Right, ink.Bottom, ink.Width, ink.Height }.Any(value => !double.IsFinite(value)))
            throw new ReportRenderingException("ODS线条或装饰墨迹范围溢出。");
        return new(ink, group);
    }

    /// <summary>输出实线或任意规范节奏的独立平端线段，先计算数量门禁再分配XML。</summary>
    /// <param name="group">专用线条所属源群组。</param><param name="line">已经验证的规范节奏。</param>
    /// <param name="start">共享规则给出的毫米起点。</param><param name="end">毫米终点。</param><param name="pen">几何与实际笔画。</param>
    /// <param name="token">每个线段检查取消。</param><returns>包含所有实际线段笔画的保守范围。</returns>
    private static LayoutRectangle AppendBody(XElement group, LineLayoutContent line, (double X, double Y) start, (double X, double Y) end, OdsLinePen pen, CancellationToken token)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(length)) throw new ReportRenderingException("ODS线条长度溢出。");
        if (line.DashPattern.Count == 0 || length == 0) return Segment(group, start, end, pen);
        double period = line.DashPattern.Sum() * pen.GeometryWidth, full = Math.Floor(length / period), remainder = length - full * period;
        double count = full * (line.DashPattern.Count / 2), prefix = 0;
        for (int index = 0; index < line.DashPattern.Count && prefix < remainder; index++)
        {
            if (index % 2 == 0) count++;
            prefix += line.DashPattern[index] * pen.GeometryWidth;
        }
        if (!double.IsFinite(count) || count > MaximumSegments) throw new ReportRenderingException($"ODS单条线的虚线段超过{MaximumSegments}段，不能截断输出。");
        LayoutRectangle ink = new(start.X, start.Y, 0, 0); int cycles = (int)Math.Ceiling(length / period);
        for (int cycle = 0; cycle < cycles; cycle++)
        {
            prefix = 0;
            for (int index = 0; index < line.DashPattern.Count; index++)
            {
                token.ThrowIfCancellationRequested(); double from = cycle * period + prefix, to = Math.Min(length, from + line.DashPattern[index] * pen.GeometryWidth);
                if (from >= length) break;
                if (index % 2 == 0) ink = Union(ink, Segment(group, (start.X + dx * from / length, start.Y + dy * from / length), (start.X + dx * to / length, start.Y + dy * to / length), pen));
                prefix += line.DashPattern[index] * pen.GeometryWidth;
            }
        }
        return ink;
    }

    /// <summary>物化毫米线段；按量化后的实际方向计算平端笔画，不虚构水平/垂直端点的外延。</summary>
    /// <param name="group">目标群组。</param><param name="start">未量化毫米起点。</param><param name="end">未量化毫米终点。</param>
    /// <param name="pen">实际颜色和笔画。</param><returns>真实平端线段的矩形墨迹上界。</returns>
    private static LayoutRectangle Segment(XElement group, (double X, double Y) start, (double X, double Y) end, OdsLinePen pen)
    {
        double x1 = Quantized(start.X), y1 = Quantized(start.Y), x2 = Quantized(end.X), y2 = Quantized(end.Y);
        double dx = x2 - x1, dy = y2 - y1, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0 && start != end) throw new ReportRenderingException("ODS虚线或线条尾段低于毫米精度，不能静默丢弃。");
        group.Add(new XElement(Draw + "line", new XAttribute(Draw + "style-name", pen.Style),
            new XAttribute(Svg + "x1", N(x1) + "mm"), new XAttribute(Svg + "y1", N(y1) + "mm"),
            new XAttribute(Svg + "x2", N(x2) + "mm"), new XAttribute(Svg + "y2", N(y2) + "mm")));
        double halfX = pen.IsVisible && length > 0 ? Math.Abs(dy / length) * pen.InkWidth / 2 : 0;
        double halfY = pen.IsVisible && length > 0 ? Math.Abs(dx / length) * pen.InkWidth / 2 : 0;
        return new(Math.Min(x1, x2) - halfX, Math.Min(y1, y2) - halfY, Math.Abs(dx) + 2 * halfX, Math.Abs(dy) + 2 * halfY);
    }

    /// <summary>创建独立轮廓路径；椭圆使用两个精确SVG弧，其他装饰保留闭合或两条开放分支。</summary>
    /// <param name="cap">已验证的非空装饰。</param><param name="at">端点毫米位置及朝线内部的弧度方向。</param>
    /// <param name="pen">专用相对尺寸基准和无填色样式。</param><returns>路径与保守笔画占用，尖角上界可能额外拒绝附近原生格。</returns>
    private static (XElement Element, LayoutRectangle Ink) Cap(LineCapSettings cap, (double X, double Y, double Angle) at, OdsLinePen pen)
    {
        double width = Math.Clamp(cap.Width, .1, 100) * pen.GeometryWidth, height = Math.Clamp(cap.Height, .1, 100) * pen.GeometryWidth;
        double radius = cap.Style switch { LineCapStyle.Circle => Math.Max(width, height) / 2, LineCapStyle.Arrow => Math.Sqrt(height * height + width * width / 4), _ => Math.Sqrt(height * height + width * width) / 2 };
        double side = 2 * radius;
        if (!double.IsFinite(side) || side < .000002) throw new ReportRenderingException("ODS线帽范围溢出或低于毫米精度。");
        LayoutRectangle frame = new(at.X - radius, at.Y - radius, side, side); double scale = 1000000 / side, cosine = Math.Cos(at.Angle), sine = Math.Sin(at.Angle);
        string data;
        if (cap.Style == LineCapStyle.Circle)
        {
            string a = Point(height / 2, 0, cosine, sine, scale), b = Point(-height / 2, 0, cosine, sine, scale);
            string arc = $" A {N(height / 2 * scale)} {N(width / 2 * scale)} {N(at.Angle * 180 / Math.PI)} 0 1 ";
            data = "M " + a + arc + b + arc + a + " Z";
        }
        else if (cap.Style == LineCapStyle.Square)
            data = "M " + Point(-height / 2, -width / 2, cosine, sine, scale) + " L " + Point(height / 2, -width / 2, cosine, sine, scale) + " L " + Point(height / 2, width / 2, cosine, sine, scale) + " L " + Point(-height / 2, width / 2, cosine, sine, scale) + " Z";
        else if (cap.Style == LineCapStyle.Diamond)
            data = "M " + Point(-height / 2, 0, cosine, sine, scale) + " L " + Point(0, -width / 2, cosine, sine, scale) + " L " + Point(height / 2, 0, cosine, sine, scale) + " L " + Point(0, width / 2, cosine, sine, scale) + " Z";
        else
            data = "M 500000 500000 L " + Point(height, -width / 2, cosine, sine, scale) + " M 500000 500000 L " + Point(height, width / 2, cosine, sine, scale);
        XElement element = OdsDrawingWriter.Geometry(Draw + "path", frame, pen.Style);
        element.Add(new XAttribute(Svg + "viewBox", "0 0 1000000 1000000"), new XAttribute(Svg + "d", data));
        double margin = cap.Style == LineCapStyle.Diamond ? pen.InkWidth * ((width + height) / Math.Min(width, height)) : cap.Style == LineCapStyle.Square ? pen.InkWidth : pen.InkWidth / 2;
        double left = Quantized(frame.Left) - margin, top = Quantized(frame.Top) - margin;
        return (element, new(left, top, Quantized(frame.Width) + 2 * margin, Quantized(frame.Height) + 2 * margin));
    }

    /// <summary>在等比例viewBox中旋转局部点，不使用各客户端可能不同的draw:transform角度约定。</summary>
    /// <param name="x">局部毫米横坐标。</param><param name="y">局部毫米纵坐标。</param><param name="cosine">方向余弦。</param>
    /// <param name="sine">方向正弦。</param><param name="scale">每毫米的viewBox坐标数。</param><returns>安全的路径数字对。</returns>
    private static string Point(double x, double y, double cosine, double sine, double scale) => N(500000 + (x * cosine - y * sine) * scale) + " " + N(500000 + (x * sine + y * cosine) * scale);

    /// <summary>验证直接布局入口不夹带未规范节奏，普通准备阶段仍由既有LineDashPattern负责规范源模型。</summary>
    /// <param name="component">普通外观。</param><param name="bounds">绝对毫米范围。</param><param name="line">最终专用参数。</param>
    private static void Validate(LayoutComponent component, LayoutRectangle bounds, LineLayoutContent line)
    {
        if (!double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)
            || bounds.Left < 0 || bounds.Top < 0 || bounds.Width < 0 || bounds.Height < 0 || bounds.Width is > 0 and < .000002 || bounds.Height is > 0 and < .000002)
            throw new ReportRenderingException("ODS线条范围必须为非负有限毫米值，非零尺寸须能在当前精度下表达。");
        if (!double.IsFinite(line.StrokeWidth) || !SKColor.TryParse(line.Color, out _) || component.Background is not null && !SKColor.TryParse(component.Background, out _))
            throw new ReportRenderingException("ODS线条必须使用有限磅线宽和有效实体颜色。");
        if (line.DashPattern is null || line.DashPattern.Count > 64 || !line.DashPattern.SequenceEqual(LineDashPattern.Normalize(line.DashPattern)))
            throw new ReportRenderingException("ODS线条须消费已规范的有限正值偶数虚线节奏，不能截断或重新解释布局。");
        ValidateCap(line.StartCap); ValidateCap(line.EndCap);
    }

    /// <summary>检查已启用装饰的种类和有限尺寸；None时未使用的宽高保持不生效。</summary>
    /// <param name="cap">不能为null的布局线帽。</param>
    private static void ValidateCap(LineCapSettings? cap)
    {
        if (cap is null || !Enum.IsDefined(cap.Style)) throw new ReportRenderingException("ODS线帽种类未定义或为空。");
        if (cap.Style != LineCapStyle.None && (!double.IsFinite(cap.Width) || !double.IsFinite(cap.Height)))
            throw new ReportRenderingException("ODS已启用线帽尺寸必须为有限线宽倍数。");
    }

    /// <summary>合并普通组件与笔画的占用，不把结果用作原生几何视口。</summary>
    /// <param name="first">已有占用。</param><param name="second">新增墨迹。</param><returns>矩形保守并集。</returns>
    private static LayoutRectangle Union(LayoutRectangle first, LayoutRectangle second)
    {
        double left = Math.Min(first.Left, second.Left), top = Math.Min(first.Top, second.Top);
        return new(left, top, Math.Max(first.Right, second.Right) - left, Math.Max(first.Bottom, second.Bottom) - top);
    }

    /// <summary>按实际XML数值精度处理坐标或磅笔画，防止占用遗漏舍入墨迹。</summary>
    /// <param name="value">待写出的有限值。</param><returns>序列化后的数值。</returns>
    private static double Quantized(double value) => double.Parse(N(value), CultureInfo.InvariantCulture);
}

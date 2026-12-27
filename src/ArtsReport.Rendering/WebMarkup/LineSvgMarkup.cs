using System.Globalization;
using System.Net;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering.WebMarkup;

namespace ArtsReport.Rendering;

/// <summary>把统一直线布局转换为 HTML 预览和 SVG 导出共同消费的矢量片段。</summary>
public static class LineSvgMarkup
{
    /// <summary>生成不包含外层 svg 的直线、虚线和两端线帽标记。</summary>
    public static string Build(LineLayoutContent line, double x, double y, double width, double height)
    {
        (double nx1, double ny1, double nx2, double ny2) = LineDrawingGeometry.GetEndpoints(line, width, height);
        double x1 = x + nx1 * width, y1 = y + ny1 * height, x2 = x + nx2 * width, y2 = y + ny2 * height;
        string color = WebUtility.HtmlEncode(ReportWebColor.ToCss(line.Color));
        // 共享布局笔画为磅，HTML/SVG坐标为96DPI像素；虚线及线帽必须使用转换后的同一宽度。
        double pixelStrokeWidth = ReportUnitConverter.PointsToPixels(Math.Max(.1, line.StrokeWidth));
        string strokeWidth = N(pixelStrokeWidth);
        string dash = line.DashPattern.Count == 0 ? string.Empty : $" stroke-dasharray=\"{string.Join(" ", line.DashPattern.Select(value => N(value * pixelStrokeWidth)))}\"";
        StringBuilder builder = new();
        builder.Append($"<line x1=\"{N(x1)}\" y1=\"{N(y1)}\" x2=\"{N(x2)}\" y2=\"{N(y2)}\" stroke=\"{color}\" stroke-width=\"{strokeWidth}\"{dash}/>");
        double angle = Math.Atan2(y2 - y1, x2 - x1) * 180 / Math.PI;
        AppendCap(builder, line.StartCap, x1, y1, angle, pixelStrokeWidth, color);
        AppendCap(builder, line.EndCap, x2, y2, angle + 180, pixelStrokeWidth, color);
        return builder.ToString();
    }

    /// <summary>写出一个以端点为原点、朝线段内部展开的线帽。</summary>
    private static void AppendCap(StringBuilder builder, LineCapSettings cap, double x, double y, double angle, double strokeWidth, string color)
    {
        if (cap.Style == LineCapStyle.None) return;
        double capWidth = Math.Clamp(cap.Width, .1, 100) * Math.Max(.1, strokeWidth);
        double capHeight = Math.Clamp(cap.Height, .1, 100) * Math.Max(.1, strokeWidth);
        builder.Append($"<g class=\"line-cap {cap.Style.ToString().ToLowerInvariant()}\" transform=\"translate({N(x)} {N(y)}) rotate({N(angle)})\" fill=\"none\" stroke=\"{color}\" stroke-width=\"{N(Math.Max(.1, strokeWidth))}\">");
        switch (cap.Style)
        {
            case LineCapStyle.Circle:
                builder.Append($"<ellipse cx=\"0\" cy=\"0\" rx=\"{N(capHeight / 2)}\" ry=\"{N(capWidth / 2)}\"/>");
                break;
            case LineCapStyle.Square:
                builder.Append($"<rect x=\"{N(-capHeight / 2)}\" y=\"{N(-capWidth / 2)}\" width=\"{N(capHeight)}\" height=\"{N(capWidth)}\"/>");
                break;
            case LineCapStyle.Diamond:
                builder.Append($"<path d=\"M {N(-capHeight / 2)} 0 L 0 {N(-capWidth / 2)} L {N(capHeight / 2)} 0 L 0 {N(capWidth / 2)} Z\"/>");
                break;
            case LineCapStyle.Arrow:
                builder.Append($"<path d=\"M 0 0 L {N(capHeight)} {N(-capWidth / 2)} M 0 0 L {N(capHeight)} {N(capWidth / 2)}\"/>");
                break;
        }
        builder.Append("</g>");
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

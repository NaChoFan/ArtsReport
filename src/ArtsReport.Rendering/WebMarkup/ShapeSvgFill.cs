using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Rendering;

/// <summary>为设计画布和 HTML 预览、打印统一生成形状内部的 SVG 渐变及斜线。仅输出数值和经过规范化的颜色。</summary>
internal static class ShapeSvgFill
{
    /// <summary>为百分比视口中的闭合图形构造局部画刷。返回定义节点和供轮廓引用的内部地址。</summary>
    /// <param name="pattern">用户选择的双色填充。</param>
    /// <param name="firstColor">中心、起点或斜线颜色。</param>
    /// <param name="width">形状宽度，单位毫米。</param>
    /// <param name="height">形状高度，单位毫米。</param>
    /// <param name="key">当前文档中的图形标识，禁止将模板名称直接拼入标记。</param>
    /// <returns>可插入当前 SVG 的安全定义及其填充引用。</returns>
    internal static (string Definition, string Paint) Create(ShapeFillPattern pattern, string? firstColor, double width, double height, int key)
    {
        string id = $"shape-brush-{key:X}";
        string first = Color(firstColor, "#000000"), last = Color(pattern.EndColor, "#FFFFFF");
        string definition = pattern.Kind switch
        {
            ShapeFillPatternKind.PathGradient => FormattableString.Invariant(
                $"<radialGradient id=\"{id}\" gradientUnits=\"userSpaceOnUse\" cx=\"50\" cy=\"50\" r=\"{Math.Sqrt(5000):0.######}\"><stop offset=\"0\" stop-color=\"{first}\"/><stop offset=\"1\" stop-color=\"{last}\"/></radialGradient>"),
            ShapeFillPatternKind.LinearGradient => Linear(id, first, last, pattern),
            _ => Hatch(id, first, last, pattern.Kind, width, height),
        };
        return ($"<defs>{definition}</defs>", $"url(#{id})");
    }

    // 斜线的节距以设计像素计。反向补偿百分比视口的宽高缩放，宽窄不同的形状得到同样的线距。
    private static string Hatch(string id, string first, string last, ShapeFillPatternKind kind, double width, double height)
    {
        double sx = 100 / Math.Max(1, LayoutUnitConverter.MillimetersToPixels(width));
        double sy = 100 / Math.Max(1, LayoutUnitConverter.MillimetersToPixels(height));
        string path = kind == ShapeFillPatternKind.BackwardDiagonal ? "M-1 9L9 -1M-1 1L1 -1M7 9L9 7" : "M-1 -1L9 9M-1 7L1 9M7 -1L9 1";
        return FormattableString.Invariant($"<pattern id=\"{id}\" width=\"8\" height=\"8\" patternUnits=\"userSpaceOnUse\" patternTransform=\"scale({sx:0.######} {sy:0.######})\"><rect width=\"8\" height=\"8\" fill=\"{last}\"/><path d=\"{path}\" stroke=\"{first}\"/></pattern>");
    }

    // 沿穿过中心的渐变轴投影四角。焦点两侧分别平滑过渡，端点焦点自然退化为单向渐变。
    private static string Linear(string id, string first, string last, ShapeFillPattern pattern)
    {
        var (dx, dy) = Axis(pattern.Angle);
        StringBuilder svg = new();
        svg.Append(FormattableString.Invariant($"<linearGradient id=\"{id}\" gradientUnits=\"userSpaceOnUse\" x1=\"{50 - dx:0.######}\" y1=\"{50 - dy:0.######}\" x2=\"{50 + dx:0.######}\" y2=\"{50 + dy:0.######}\">"));
        foreach (var (offset, color) in Stops(first, last, pattern))
            svg.Append(FormattableString.Invariant($"<stop offset=\"{offset:0.######}\" stop-color=\"{color}\"/>"));
        return svg.Append("</linearGradient>").ToString();
    }

    /// <summary>计算以形状中心为原点的百分比半轴，供 SVG 和原生绘图共用。</summary>
    internal static (double X, double Y) Axis(double degrees)
    {
        double angle = double.IsFinite(degrees) ? degrees % 360 * Math.PI / 180 : 0;
        double x = Math.Cos(angle), y = Math.Sin(angle), radius = 50 * (Math.Abs(x) + Math.Abs(y));
        return (x * radius, y * radius);
    }

    /// <summary>以相同的焦点位置和色值序列渲染 SVG、PNG 与 PDF。</summary>
    internal static List<(double Offset, string Color)> Stops(string first, string last, ShapeFillPattern pattern)
    {
        double focus = Limit(pattern.Focus), contrast = Limit(pattern.Contrast);
        List<(double, string)> stops = [];
        if (focus > 0) AddStops(0, focus, false);
        if (focus < 1) AddStops(focus, 1, true);
        return stops;

        static double Limit(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1;
        void AddStops(double start, double end, bool reverse)
        {
            const int segments = 12;
            for (int i = start == 0 ? 0 : 1; i <= segments; i++)
            {
                double t = (double)i / segments;
                double mix = contrast * (1 - Math.Cos(Math.PI * (reverse ? 1 - t : t))) / 2;
                string color = Blend(first, last, mix);
                stops.Add((start + t * (end - start), color));
            }
        }
    }

    private static string Blend(string a, string b, double mix)
    {
        int Channel(int offset)
        {
            int x = int.Parse(a.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int y = int.Parse(b.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return (int)Math.Round(x + mix * (y - x));
        }
        return $"#{Channel(1):X2}{Channel(3):X2}{Channel(5):X2}";
    }

    internal static string Color(string? value, string fallback)
    {
        string text = value?.Trim() ?? "";
        if (text.Length is 7 or 9 && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit)) return "#" + text[^6..];
        if (text.Length == 4 && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit))
            return $"#{text[1]}{text[1]}{text[2]}{text[2]}{text[3]}{text[3]}";
        var named = System.Drawing.Color.FromName(text);
        return named.IsKnownColor && !named.IsSystemColor ? $"#{named.R:X2}{named.G:X2}{named.B:X2}" : fallback;
    }
}

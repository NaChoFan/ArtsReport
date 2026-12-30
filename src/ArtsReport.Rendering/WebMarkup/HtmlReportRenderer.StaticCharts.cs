using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Rendering;

public sealed partial class HtmlReportRenderer
{
    /// <summary>绘制原生模板内的固定分类系列。几何参数仅从已验证的数据点计算，原始选项不写入标记。</summary>
    private static void AppendStaticChart(StringBuilder b, ChartLayoutContent chart, IReadOnlyList<ChartLayoutSeries> series)
    {
        var style = series[0].StaticStyle!;
        string? kind = style.GetValueOrDefault("StaticChartType");
        bool depth = style.GetValueOrDefault("StaticDepth") == "true";
        string[] colors = style.GetValueOrDefault("StaticPalette") switch
        {
            "Pastel" => ["#75afc9", "#65bf60", "#c37bc9", "#df8e8b", "#6696c0"],
            "SemiTransparent" => ["#ff6666", "#66ff66", "#6666ff", "#ffff66", "#66ffff", "#ff66ff", "#d6b875"],
            "Fire" => ["#ffd700", "#ff4500", "#c00000", "#ff8c00"],
            "Excel" => ["#9999ff", "#993366", "#ffffcc", "#ccffff"],
            _ => ["#418cf0", "#fcb441", "#e0400a", "#056492", "#bfbfbf", "#1a3b69", "#ffe382"],
        };
        bool side = chart.ShowLegend && chart.LegendPosition is ChartLegendPosition.Right or ChartLegendPosition.TopRight or ChartLegendPosition.Left;
        bool top = chart.ShowLegend && chart.LegendPosition == ChartLegendPosition.Top;
        bool bottomLegend = chart.ShowLegend && chart.LegendPosition == ChartLegendPosition.Bottom;
        int space = chart.ShowLegend || chart.Title.Length != 0 ? 8 : 0;
        int offset = space + (top ? 7 : 0);
        int left = side && chart.LegendPosition == ChartLegendPosition.Left ? -29 : 0;
        string font = chart.Title.Length != 0 ? "3.3" : "5";
        b.Append($"<svg viewBox=\"{left} {-offset} {(side ? 129 : 100)} {70+offset+(bottomLegend ? 7 : 0)}\" role=\"img\" aria-label=\"{Encode(chart.Title)}\" font-family=\"Segoe UI\" font-size=\"{font}\">");
        if (chart.Title.Length != 0)
            b.Append($"<text x=\"50\" y=\"{6-offset}\" font-size=\"4.5\" text-anchor=\"middle\">{Encode(chart.Title)}</text>");
        var points = series[0].Points;
        if (chart.ShowLegend)
        {
            string[] labels = kind is "Pie" or "Doughnut" or "Pyramid" or "Funnel"
                ? points.Select(p => p.Category).ToArray() : series.Select(s => s.Name).ToArray();
            for (int i = 0; i < labels.Length; i++)
            {
                double x = side ? (left < 0 ? left : 98) : 2 + 96d * i / labels.Length;
                double y = side ? 8 + 4*i : top ? -2 : 75;
                b.Append($"<rect x=\"{N(x)}\" y=\"{N(y-2.5)}\" width=\"5\" height=\"2.5\" fill=\"{colors[i%colors.Length]}\"/>");
                b.Append($"<text x=\"{N(x+6)}\" y=\"{N(y)}\" font-size=\"3\">{Encode(labels[i])}</text>");
            }
        }
        if (kind is "Doughnut" or "Pie" or "Funnel" or "Pyramid" or "Radar")
        {
            DrawStaticSegments(b, series, colors, kind, depth, style.GetValueOrDefault("StaticStyle") ?? "");
            b.Append("</svg>");
            return;
        }
        if (kind is "Bar" or "RangeBar")
        {
            DrawStaticBars(b, series, colors, kind == "RangeBar", depth);
            b.Append("</svg>");
            return;
        }
        if (kind is "Kagi" or "Renko")
        {
            DrawPriceSeries(b, series, colors, kind == "Kagi");
            b.Append("</svg>");
            return;
        }
        int count = series.Max(s => s.Points.Count);
        bool stacked = kind is "StackedArea" or "StackedArea100";
        bool percent = kind == "StackedArea100";
        double[] sums = stacked ? Enumerable.Range(0,count).Select(i => series.Sum(s => s.Points.ElementAtOrDefault(i)?.Value ?? 0)).ToArray() : [];
        var values = series.SelectMany(s => s.Points).SelectMany(p => kind is "SplineRange" or "Range" or "Candlestick"
            ? (p.AdditionalValues ?? []).Prepend(p.Value) : Enumerable.Repeat(p.Value,1)).ToArray();
        double high = percent ? 100 : stacked ? sums.Max() : Math.Max(0,values.Max());
        double low = Math.Min(0, values.Min());
        double step = StaticTick(high - low);
        high = (Math.Floor(high / step) + 1) * step;
        if (percent) high = 100;
        if (kind == "Bubble") low -= step;
        double Y(double v) => 60 - (v - low) / (high - low) * 52;
        bool linear = stacked || kind is "SplineArea" or "Spline" or "SplineRange" or "Area" or "Line" or "Range" or "Point";
        double width = 80d / Math.Max(1, linear ? count - 1 : count + 1);
        double X(int i) => 14 + width * (linear ? i : i + 1);
        if (depth) b.Append("<path d=\"M14 8l5 -4v51l-5 5ZM14 60h80l5 -5H19Z\" fill=\"#bbb\" stroke=\"#777\" stroke-width=\".3\"/>");
        for (int tick = 0; tick <= 12 && low + tick * step <= high; tick++)
        {
            double n = low + tick * step;
            b.Append($"<path d=\"M14 {N(Y(n))}h80\" stroke=\"#aaa\" stroke-width=\".25\"/><text x=\"12\" y=\"{N(Y(n)+1.5)}\" text-anchor=\"end\">{N(n)}</text>");
        }
        for (int i = 0; i < points.Count; i++)
            b.Append($"<path d=\"M{N(X(i))} 8v52\" stroke=\"#aaa\" stroke-width=\".25\"/><text x=\"{N(X(i))}\" y=\"67\" text-anchor=\"middle\">{Encode(points[i].Category)}</text>");
        b.Append("<path d=\"M14 8v52h80\" stroke=\"black\" stroke-width=\".4\" fill=\"none\"/>");
        double[] accumulated = new double[count];
        for (int s = 0; s < series.Count; s++)
        {
            var data = series[s].Points;
            string color = colors[s % colors.Length];
            string? type = series[s].StaticStyle?.GetValueOrDefault("StaticChartType");
            if (linear && type is not ("Point" or "Bubble"))
            {
                bool smooth = type is "SplineArea" or "SplineRange" or "Spline";
                bool line = type is "Spline" or "Line";
                var lower = data.Select((p,i) => (X(i), Y(stacked ? accumulated[i] : p.AdditionalValues?.FirstOrDefault() ?? 0))).Reverse().ToArray();
                var upper = data.Select((p,i) =>
                {
                    double value = percent ? (sums[i] == 0 ? 0 : p.Value*100/sums[i]) : p.Value;
                    if (stacked) value = accumulated[i] += value;
                    return (X(i), Y(value));
                }).ToArray();
                string curve = Segment(upper, smooth);
                if (!line) curve += " L" + Segment(lower, smooth) + "Z";
                string opacity = style.GetValueOrDefault("StaticPalette") == "SemiTransparent" ? ".72" : "1";
                b.Append($"<path d=\"M{curve}\" stroke=\"{color}\" stroke-width=\".6\" fill-opacity=\"{opacity}\" fill=\"{(line ? "none" : color)}\"/>");
                continue;
            }
            for (int i = 0; i < data.Count; i++)
            {
                var p = data[i];
                double x = X(i), y = Y(p.Value);
                double w = width * .8 / series.Count;
                if (type is "Bubble" or "Point")
                {
                    double r = type == "Point" ? 1.1 : Math.Clamp(Math.Abs(p.AdditionalValues?.FirstOrDefault() ?? 1) * 1.35, .55, 8);
                    b.Append(s % 2 == 0 ? $"<rect x=\"{N(x-r)}\" y=\"{N(y-r)}\" width=\"{N(2*r)}\" height=\"{N(2*r)}\" fill=\"{color}\"/>" :
                        $"<circle cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"{N(r)}\" fill=\"{color}\"/>");
                    continue;
                }
                double bottom = Y(0);
                if (kind == "Candlestick" && p.AdditionalValues is [var min, var open, var close, ..])
                {
                    b.Append($"<path d=\"M{N(x)} {N(y)}V{N(Y(min))}\" stroke=\"{color}\"/>");
                    y = Y(close);
                    bottom = Y(open);
                }
                x += (s - series.Count / 2d) * w;
                if (depth) b.Append($"<path d=\"M{N(x)} {N(y)}l2 -2h{N(w)}l-2 2Z M{N(x+w)} {N(y)}l2 -2v{N(bottom-y)}l-2 2Z\" fill=\"{color}\" opacity=\".8\"/>");
                b.Append($"<rect x=\"{N(x)}\" y=\"{N(Math.Min(y,bottom))}\" width=\"{N(w)}\" height=\"{N(Math.Abs(y-bottom))}\" fill=\"{color}\"/>");
            }
        }
        b.Append("</svg>");

        static string N(double n) => FormatSvgNumber(n);
        static string Segment((double X, double Y)[] items, bool smooth)
        {
            var path = new StringBuilder($"{N(items[0].X)} {N(items[0].Y)}");
            for (int i = 1; i < items.Length; i++)
            {
                var a = items[i - 1];
                var z = items[i];
                string middle = N((a.X + z.X) / 2);
                path.Append(smooth ? $" C{middle} {N(a.Y)} {middle} {N(z.Y)} {N(z.X)} {N(z.Y)}" : $" L{N(z.X)} {N(z.Y)}");
            }
            return path.ToString();
        }
    }

    /// <summary>按一、二、五的十进制倍数生成坐标间距。</summary>
    private static double StaticTick(double range)
    {
        if (range <= 0 || !double.IsFinite(range)) return 1;
        double unit = Math.Pow(10, Math.Floor(Math.Log10(range / 4)));
        double normalized = range / 4 / unit;
        return unit * (normalized switch { <= 1 => 1, <= 2 => 2, <= 5 => 5, _ => 10 });
    }

    /// <summary>横条和范围图以每个分类对应的数值或两个端点确定水平区间。</summary>
    private static void DrawStaticBars(StringBuilder b, IReadOnlyList<ChartLayoutSeries> series, string[] colors, bool range, bool depth)
    {
        static string N(double n) => FormatSvgNumber(n);
        var points = series[0].Points;
        double[] values = series.SelectMany(s => s.Points).SelectMany(p => new[] { p.Value, p.AdditionalValues?.FirstOrDefault() ?? 0 }).ToArray();
        double low = Math.Min(0, values.Min());
        double step = StaticTick(values.Max()-low);
        double high = Math.Max(step, (Math.Floor(values.Max()/step)+1)*step);
        double X(double n) => 20 + (n-low)/(high-low)*74;
        double size = 52d / series.Max(s => s.Points.Count);
        for (int k = 0; k <= 12 && low + k*step <= high; k++)
        {
            double value = low + k*step;
            b.Append($"<path d=\"M{N(X(value))} 6v53\" stroke=\"#aaa\" stroke-width=\".25\"/><text x=\"{N(X(value))}\" y=\"65\" text-anchor=\"middle\">{N(value)}</text>");
        }
        for (int i = 0; i < points.Count; i++)
            b.Append($"<text x=\"19\" y=\"{N(60-(i+.5)*size)}\" text-anchor=\"end\">{Encode(points[i].Category)}</text>");
        double height = size*.8/series.Count;
        for (int s = 0; s < series.Count; s++)
            for (int i = 0; i < series[s].Points.Count; i++)
            {
                var p = series[s].Points[i];
                double x = X(p.Value), end = X(range ? p.AdditionalValues?.FirstOrDefault() ?? 0 : 0);
                double y = 59 - (i+.9)*size + s*height;
                string color = colors[s%colors.Length];
                b.Append($"<rect x=\"{N(Math.Min(x,end))}\" y=\"{N(y)}\" width=\"{N(Math.Abs(end-x))}\" height=\"{N(height)}\" fill=\"{color}\"/>");
                if (depth) b.Append($"<path d=\"M{N(Math.Min(x,end))} {N(y)}l2 -2h{N(Math.Abs(end-x))}l-2 2Z\" fill=\"{color}\" opacity=\".7\"/>");
            }
    }

    /// <summary>按真实分类数值绘制漏斗、圆环和雷达系列。</summary>
    private static void DrawStaticSegments(StringBuilder b, IReadOnlyList<ChartLayoutSeries> series, string[] colors,
        string kind, bool depth, string custom)
    {
        var points = series[0].Points;
        double total = points.Sum(p => Math.Abs(p.Value));
        if (total <= 0) return;
        static string N(double n) => FormatSvgNumber(n);
        static string Polar(double angle, double r) => $"{N(50 + r*Math.Cos(angle))} {N(35 + r*Math.Sin(angle))}";
        bool outside = custom.Contains("PieLabelStyle=Outside", StringComparison.Ordinal);
        double radius = outside ? 21 : 31;
        double inner = kind == "Pie" ? 0 : radius * .4;
        foreach (string property in custom.Split(',', StringSplitOptions.TrimEntries))
            if (property.StartsWith("DoughnutRadius=", StringComparison.Ordinal) &&
                int.TryParse(property[15..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                inner = radius * (100 - Math.Clamp(n, 1, 99)) / 100;
        double part = 0, max = series.SelectMany(s => s.Points).Max(p => Math.Abs(p.Value));
        if (kind == "Radar")
            for (int i = 1; i <= 4; i++) b.Append($"<circle cx=\"50\" cy=\"35\" r=\"{i*7}\" stroke=\"silver\" stroke-width=\".3\" fill=\"none\"/>");
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            string color = colors[i % colors.Length];
            double next = part + Math.Abs(p.Value) / total;
            string label = Encode(p.Category);
            if (kind is "Funnel" or "Pyramid")
            {
                double x = 38 * (1-part), w = 38 * (1-next), y = 3 + 60*part, h = 3 + 60*next;
                if (kind == "Pyramid") (y, h) = (66-y, 66-h);
                b.Append($"<polygon points=\"{N(50-x)} {N(y)} {N(50+x)} {N(y)} {N(50+w)} {N(h)} {N(50-w)} {N(h)}\" fill=\"{color}\"/>");
                b.Append($"<text x=\"{(depth ? 84 : 1)}\" y=\"{N((h+y)/2+1)}\">{label}: {N(p.Value)}</text>");
            }
            else if (kind == "Radar")
            {
                double a = Math.Tau*i/points.Count - Math.PI/2;
                b.Append($"<path d=\"M50 35L{Polar(a,28)}\" stroke=\"black\" stroke-width=\".4\"/><text x=\"{N(50+32*Math.Cos(a))}\" y=\"{N(37+32*Math.Sin(a))}\" text-anchor=\"middle\">{label}</text>");
            }
            else
            {
                double a = part*Math.Tau, z = next*Math.Tau, m = (a+z)/2;
                int large = next-part > .5 ? 1 : 0;
                string path = $"M{Polar(a,radius)} A{N(radius)} {N(radius)} 0 {large} 1 {Polar(z,radius)} L{Polar(z,inner)} A{N(inner)} {N(inner)} 0 {large} 0 {Polar(a,inner)}Z";
                if (depth) b.Append($"<path transform=\"translate(0 16) scale(1 .64)\" d=\"{path}\" fill=\"{color}\" opacity=\".85\"/>");
                string projection = depth ? " transform=\"translate(0 11) scale(1 .64)\"" : "";
                b.Append($"<path{projection} d=\"{path}\" fill=\"{color}\"/>");
                double r = outside ? 39 : (radius+inner)/2;
                b.Append($"<text x=\"{N(50+r*Math.Cos(m))}\" y=\"{N(36+r*Math.Sin(m)*(depth ? .64 : 1))}\" text-anchor=\"middle\">{label}</text>");
            }
            part = next;
        }
        if (kind != "Radar") return;
        for (int i = 0; i < series.Count; i++)
        {
            var spokes = series[i].Points.Select((p,k) => Polar(Math.Tau*k/points.Count - Math.PI/2, Math.Abs(p.Value)/max*23));
            b.Append($"<polygon points=\"{string.Join(" ",spokes)}\" fill=\"{colors[i%colors.Length]}\" fill-opacity=\".68\"/>");
        }
    }
}

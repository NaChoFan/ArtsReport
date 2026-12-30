using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Rendering;

/// <summary>按组件实际宽高准备单系列的矢量图元。网页预览、浏览器打印及原生打印共用同一套坐标。</summary>
internal sealed class BoundSeriesPlot
{
    internal abstract record Mark;
    internal sealed record Shape(string Path, string Color, double Stroke = 0, bool Shaded = false,
        ChartLayoutPoint? Source = null) : Mark;
    internal sealed record Bar(double X, double Y, double Width, double Height, string Color, ChartLayoutPoint Source) : Mark;
    internal sealed record Caption(double X, double Y, string Text, double Size, string Align = "start") : Mark;
    private sealed record Callout(double X, double Y, double ElbowX, double ElbowY, ChartLayoutPoint Point);

    private static readonly string[] SeaGreen = ["#2e8b57", "#66cdaa", "#4682b4", "#008b8b", "#5f9ea0",
        "#3cb371", "#48d1cc", "#b0c4de", "#8fbc8f", "#87ceeb"];
    private static readonly string[] Default = ["#418cf0", "#fcb441", "#e0400a", "#056492", "#bfbfbf", "#1a3b69", "#ffe382"];
    internal List<Mark> Marks { get; } = [];
    internal double Width { get; private init; }
    internal double Height { get; private init; }
    internal double ShadeTop { get; private set; }
    internal double ShadeBottom { get; private set; }
    private double Heading { get; init; }

    /// <summary>只在明确选择了绑定系列样式时启用。普通图表、组合图和静态图沿用原有绘制路径。</summary>
    internal static BoundSeriesPlot? Create(ChartLayoutContent chart, double widthMm, double heightMm)
    {
        if (chart.Series is not [{ DisplayOptions: { } settings, Points.Count: > 0 } series]
            || widthMm <= 0 || heightMm <= 0 || series.Points.Any(point => !double.IsFinite(point.Value))) return null;
        var plot = new BoundSeriesPlot
        {
            Width = LayoutUnitConverter.MillimetersToPixels(widthMm),
            Height = LayoutUnitConverter.MillimetersToPixels(heightMm),
            Heading = string.IsNullOrEmpty(chart.Title) ? 0 : Math.Min(24, heightMm),
        };
        if (plot.Heading > 0) plot.Marks.Add(new Caption(plot.Width / 2, plot.Heading * .72, chart.Title, plot.Heading * .62, "middle"));
        bool labels = settings.GetValueOrDefault("DataLabel") == "CategoryCurrency";
        switch (chart.Kind)
        {
            case ChartKind.Doughnut when labels && settings.GetValueOrDefault("PieLabelStyle") == "Outside":
                plot.Ring(series, settings);
                break;
            case ChartKind.HorizontalBar when labels:
                plot.RankedBars(series, settings);
                break;
            case ChartKind.Line when settings.GetValueOrDefault("FastLine") == "true":
                plot.FastLine(series, settings);
                break;
            default: return null;
        }
        return plot;
    }

    /// <summary>原型的扇区从三点钟位置顺时针排列。外引线分左右两侧避让，挤占时缩小标签，保持圆形和透明空心。</summary>
    private void Ring(ChartLayoutSeries series, IReadOnlyDictionary<string, string> settings)
    {
        var colors = settings.GetValueOrDefault("Palette") == "SeaGreen" ? SeaGreen : Default;
        string leader = Color(settings.GetValueOrDefault("PieLineColor"), "#696969");
        bool shaded = settings.GetValueOrDefault("PieDrawingStyle") == "Concave";
        double sum = series.Points.Sum(p => Math.Abs(p.Value));
        if (sum <= 0 || !double.IsFinite(sum)) return;
        double cx = Width / 2, cy = (Height + Heading) / 2;
        double radius = .94 * .55 * Math.Min(cx, cy - Heading);
        double hole = .41 * radius;
        // 凹面高光覆盖内侧扇区，圆心水平线仅呈现底色，外缘保留原调色板。
        ShadeTop = cy - .9 * radius;
        ShadeBottom = cy + .9 * radius;
        double angle = 0;
        List<Callout> labels = [];
        foreach (var point in series.Points)
        {
            double arc = Math.Tau * Math.Abs(point.Value) / sum;
            if (arc <= 0) continue;
            double middle = angle + arc / 2;
            double dx = radius * Math.Cos(middle), dy = radius * Math.Sin(middle);
            string color = colors[labels.Count % colors.Length];
            Marks.Add(new Shape(Sector(radius), color, Source: point));
            if (shaded) Marks.Add(new Shape(Sector(radius * .9), color, Shaded: true));
            labels.Add(new(cx + dx, cy + dy, cx + dx * 1.2, cy + dy * 1.2, point));
            angle += arc;

            string Sector(double r)
            {
                // 每个半弧均小于或等于 180 度，即使只有一个分类也生成完整圆环。
                string At(double t, double distance) => $"{F(cx + distance * Math.Cos(t))} {F(cy + distance * Math.Sin(t))}";
                string Edge(double size, bool clockwise) => $"A{F(size)} {F(size)} 0 0 {(clockwise ? 1 : 0)} ";
                return $"M{At(angle, r)}{Edge(r, true)}{At(middle, r)}{Edge(r, true)}{At(angle + arc, r)}" +
                    $"L{At(angle + arc, hole)}{Edge(hole, false)}{At(middle, hole)}{Edge(hole, false)}{At(angle, hole)}Z";
            }
        }
        foreach (var side in labels.GroupBy(label => label.X < cx))
        {
            int direction = side.Key ? -1 : 1;
            var ordered = side.OrderBy(label => label.ElbowY).ToArray();
            double size = Math.Min(12, (Height - Heading) / (ordered.Length * 2.8));
            double step = size * 2.72, previous = Heading - step / 2;
            for (int i = 0; i < ordered.Length; i++)
            {
                var label = ordered[i];
                double y = Math.Min(Math.Max(previous + step, label.ElbowY), Height - (ordered.Length - i - .5) * step);
                previous = y;
                double end = label.ElbowX + direction * radius * .2;
                Marks.Add(new Shape($"M{F(label.X)} {F(label.Y)}L{F(label.ElbowX)} {F(y)}H{F(end)}", leader, 1));
                double x = end + direction * 3;
                string amount = Currency(label.Point.Value);
                double room = side.Key ? x : Width - x;
                double font = Math.Min(size, Math.Max(1, room / Math.Max(1, Math.Max(Length(label.Point.Category), Length(amount)))));
                Marks.Add(new Caption(x, y - font * .33, label.Point.Category, font, side.Key ? "end" : "start"));
                Marks.Add(new Caption(x, y + font, amount, font, side.Key ? "end" : "start"));
            }
        }
    }

    /// <summary>将汇总值映射到向上取整的金额轴，侧边空间不足的标签放在条形末端内部。</summary>
    private void RankedBars(ChartLayoutSeries series, IReadOnlyDictionary<string, string> settings)
    {
        double maximum = series.Points.Max(p => Math.Abs(p.Value));
        double unit = maximum > 0 ? Math.Pow(10, Math.Floor(Math.Log10(maximum))) : 1;
        double axis = Math.Max(1, Math.Floor(maximum / unit) + 1) * unit;
        double pitch = (Height - Heading) * .94 / (series.Points.Count + 1);
        double left = Width * .03;
        double font = Math.Min(12, pitch * .65);
        for (int i = 0; i < series.Points.Count; i++)
        {
            var point = series.Points[i];
            double width = Width * .94 * Math.Abs(point.Value) / axis;
            double center = Heading + (Height - Heading) * .03 + pitch * (i + 1);
            string color = point.IsCollected ? Color(settings.GetValueOrDefault("CollectedItemColor"), "#5f9ea0")
                : Color(series.Color, "#4e79a7");
            Marks.Add(new Bar(left, center - pitch * .4, width, pitch * .8, color, point));
            string text = $"{point.Category}: {Currency(point.Value)}";
            bool inside = left + width + 5 + font * Length(text) > Width;
            double available = inside ? width - 5 : Width - left - width - 5;
            double size = Math.Min(font, Math.Max(1, available / Math.Max(1, Length(text))));
            Marks.Add(new Caption(left + width + (inside ? -3 : 5), center + size * .37, text, size, inside ? "end" : "start"));
        }
    }

    /// <summary>按日历日期保留缺月的空档，不虚构缺失点。两端各留一个最短采样周期。</summary>
    private void FastLine(ChartLayoutSeries series, IReadOnlyDictionary<string, string> settings)
    {
        var points = series.Points;
        double[] positions = new double[points.Count];
        bool temporal = settings.GetValueOrDefault("TimeScale") == "true";
        for (int i = 0; i < positions.Length && temporal; i++)
        {
            string key = points[i].Category;
            temporal = DateTime.TryParseExact(key, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || DateTime.TryParse(key, CultureInfo.CurrentCulture, DateTimeStyles.None, out date);
            positions[i] = date.Ticks / (double)TimeSpan.TicksPerDay;
        }
        if (!temporal) for (int i = 0; i < positions.Length; i++) positions[i] = i;
        double[] sorted = positions.Distinct().Order().ToArray();
        double margin = sorted.Zip(sorted.Skip(1), (a, b) => b - a).DefaultIfEmpty(1).Min();
        double low = Math.Min(0, points.Min(p => p.Value)), high = Math.Max(0, points.Max(p => p.Value));
        // 按 1、2、5 的十进制倍数选择主刻度。上端留一格后最多七段，避免峰值贴边。
        double span = high - low;
        double unit = span > 0 ? Math.Pow(10, Math.Floor(Math.Log10(span / 5))) : 1;
        double tick = 2 * unit;
        if (span / tick >= 7) tick = 5 * unit;
        if (span / tick >= 7) tick = 10 * unit;
        high = (Math.Floor(high / tick) + 1) * tick;
        low = Math.Floor(low / tick) * tick;
        var path = new StringBuilder();
        for (int i = 0; i < points.Count; i++)
        {
            double x = Width * (.03 + .94 * (positions[i] - sorted[0] + margin) / (sorted[^1] - sorted[0] + 2 * margin));
            double y = Heading + (Height - Heading) * (.03 + .94 * (high - points[i].Value) / (high - low));
            path.Append(i == 0 ? 'M' : 'L').Append(F(x)).Append(' ').Append(F(y));
        }
        double stroke = double.TryParse(settings.GetValueOrDefault("StrokeWidth"), NumberStyles.Float, CultureInfo.InvariantCulture,
            out double thickness) && thickness is > 0 and <= 20 ? thickness : 1;
        Marks.Add(new Shape(path.ToString(), Color(series.Color, "#418cf0"), stroke));
    }

    private static string Currency(double value) => value.ToString("C2", CultureInfo.CurrentCulture);
    private static string Color(string? value, string fallback) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit) ? value : fallback;
    private static double Length(string text) => text.Sum(c => c > 255 ? 1 : char.IsUpper(c) ? .65 : char.IsWhiteSpace(c) ? .28 : .51);
    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

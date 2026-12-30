using System.Globalization;
using System.Text;
using ArtsReport.Layout;

namespace ArtsReport.Rendering;

public sealed partial class HtmlReportRenderer
{
    /// <summary>按独立价格区间绘制每个系列。转折线与砖形图不共用普通折线的逐点时间轴。</summary>
    private static void DrawPriceSeries(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series, string[] colors, bool kagi)
    {
        static string N(double number) => FormatSvgNumber(number);
        double pane = 69d / series.Count;
        for (int s = 0; s < series.Count; s++)
        {
            var data = series[s].Points;
            var settings = series[s].StaticStyle?.GetValueOrDefault("StaticStyle") ?? "";
            var steps = PriceSteps(data, settings, kagi);
            double min = Math.Min(0, data.Min(p => p.Value));
            double max = Math.Max(0, data.Max(p => p.Value));
            double tick = StaticTick((max - min)*.8);
            double ceiling = (Math.Floor(max / tick) + 1) * tick;
            double top = s*pane + 2, height = Math.Max(1, pane - 10);
            double Y(double value) => top + height * (ceiling - value) / (ceiling - min);
            string color = colors[s % colors.Length];
            for (int k = 0; k <= 12 && min + k*tick <= ceiling; k++)
            {
                double value = min + k*tick;
                if (!kagi) builder.Append($"<path d=\"M12 {N(Y(value))}h82\" stroke=\"#333\" stroke-width=\".22\"/>");
                builder.Append($"<text x=\"11\" y=\"{N(Y(value)+1)}\" text-anchor=\"end\">{N(value)}</text>");
            }
            double width = 82d / (steps.Count + 1);
            double X(int i) => 12 + (i + 1)*width;
            int labelInterval = Math.Max(1, (int)Math.Ceiling(steps.Count / 4d));
            for (int i = 0; i < steps.Count; i++)
            {
                var entry = steps[i];
                double x = X(i), y = Y(entry.End);
                if (i % labelInterval == 0)
                {
                    if (!kagi) builder.Append($"<path d=\"M{N(x)} {N(top)}v{N(height)}\" stroke=\"#333\" stroke-width=\".22\"/>");
                    builder.Append($"<text x=\"{N(x)}\" y=\"{N(top+height+4)}\" text-anchor=\"middle\">{Encode(entry.Category)}</text>");
                }
                if (kagi)
                {
                    if (i > 0)
                        builder.Append($"<path d=\"M{N(X(i-1))} {N(Y(steps[i-1].End))}H{N(x)}V{N(y)}\" stroke=\"{color}\" stroke-width=\".25\" fill=\"none\"/>");
                    builder.Append($"<path d=\"M{N(x)} {N(y-1)}l.8 1.6h-1.6Z\" fill=\"{color}\"/>");
                }
                else
                {
                    double y0 = Y(entry.Start);
                    string fill = entry.End > entry.Start ? "#fff" : color;
                    builder.Append($"<rect x=\"{N(x-width*.38)}\" y=\"{N(Math.Min(y0,y))}\" width=\"{N(width*.76)}\" height=\"{N(Math.Abs(y0-y))}\" stroke=\"{color}\" stroke-width=\".2\" fill=\"{fill}\"/>");
                }
            }
        }
    }

    /// <summary>保留首次转向的分类标签，同向价格只推进极值。砖块的尾差带到后续价格，限制异常间距的展开量。</summary>
    private static List<(string Category, double Start, double End)> PriceSteps(List<ChartLayoutPoint> data, string settings, bool kagi)
    {
        var result = new List<(string Category, double Start, double End)>();
        double prior = data[0].Value;
        if (kagi) result.Add((data[0].Category, prior, prior));
        double interval = data.Zip(data.Skip(1), (a, b) => Math.Abs(a.Value - b.Value))
            .Where(delta => delta > 0).DefaultIfEmpty(1).Min() / 4;
        string key = kagi ? "ReversalAmount=" : "BoxSize=";
        string? amount = settings.Split(',', StringSplitOptions.TrimEntries)
            .FirstOrDefault(value => value.StartsWith(key, StringComparison.OrdinalIgnoreCase))?[key.Length..];
        bool percent = amount?.EndsWith('%') == true;
        double threshold = double.TryParse(amount?.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && value > 0 && double.IsFinite(value) ? value : kagi ? 0 : interval;
        int trend = 0;
        foreach (var point in data.Skip(1))
        {
            double size = percent ? Math.Abs(prior) * threshold / 100 : threshold;
            int direction = point.Value.CompareTo(prior);
            if (direction == 0) continue;
            if (kagi)
            {
                if (direction == trend)
                    result[^1] = (result[^1].Category, result[^1].Start, point.Value);
                else if (Math.Abs(point.Value - prior) >= size)
                    result.Add((point.Category, prior, point.Value));
                else continue;
                prior = point.Value;
                trend = direction;
                continue;
            }
            if (!(size > 0) || !double.IsFinite(size)) continue;
            double boxes = Math.Floor(Math.Abs(point.Value - prior) / size + 1e-9);
            for (int i = 0; i < boxes && result.Count < 4096; i++)
            {
                double next = prior + direction * size;
                result.Add((point.Category, prior, next));
                prior = next;
            }
            if (result.Count >= 4096) break;
        }
        return result;
    }
}

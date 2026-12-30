using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>把布局层基础图表绘制为透明背景 PNG，供不支持结构化图表的导出格式复用。</summary>
public static class ChartPngEncoder
{
    private static readonly SKColor[] Palette = [SKColor.Parse("#0969DA"), SKColor.Parse("#2DA44E"), SKColor.Parse("#BF8700"), SKColor.Parse("#CF222E"), SKColor.Parse("#8250DF"), SKColor.Parse("#1B7C83")];

    /// <summary>尝试绘制柱状图、折线图或饼图；没有有限数值点时返回失败并输出空内容。</summary>
    public static bool TryEncode(ChartLayoutContent chart, double widthMm, double heightMm, out byte[] content)
    {
        ArgumentNullException.ThrowIfNull(chart);
        content = [];
        ChartLayoutSeries[] series = GetSeries(chart).Where(item => item.Points.Count > 0 && item.Points.All(point => double.IsFinite(point.Value))).ToArray();
        if (series.Length == 0) return false;
        int width = Math.Clamp((int)Math.Round(Math.Max(20, widthMm) * 4), 120, 1600);
        int height = Math.Clamp((int)Math.Round(Math.Max(15, heightMm) * 4), 90, 1200);
        using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        if (BoundSeriesPlot.Create(chart, widthMm, heightMm) is { } presentation)
        {
            BoundPlotPainter.Draw(canvas, new SKRect(0, 0, width, height), presentation);
            using var rendered = surface.Snapshot();
            using var encoded = rendered.Encode(SKEncodedImageFormat.Png, 100);
            content = encoded.ToArray();
            return content.Length > 0;
        }
        using SKPaint border = new() { Color = SKColor.Parse("#D0D7DE"), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
        canvas.DrawRect(.5f, .5f, width - 1, height - 1, border);
        using SKPaint title = new() { Color = SKColor.Parse("#24292F"), TextSize = Math.Clamp(height / 12f, 11, 24), IsAntialias = true, TextAlign = SKTextAlign.Center };
        canvas.DrawText(chart.Title ?? string.Empty, width / 2f, title.TextSize + 5, title);
        SKRect plot = new(12, title.TextSize + 12, width - 10, height - 10);
        if (chart.Kind == ChartKind.Pie) DrawPie(canvas, plot, series[0].Points, doughnut: false);
        else if (chart.Kind == ChartKind.Doughnut) DrawPie(canvas, plot, series[0].Points, doughnut: true);
        else if (chart.Kind == ChartKind.Radar) DrawRadar(canvas, plot, series);
        else if (chart.Kind == ChartKind.StackedBar) DrawStackedBars(canvas, plot, series);
        else if (chart.Kind == ChartKind.HorizontalBar) DrawHorizontalBars(canvas, plot, series);
        else
        {
            ChartLayoutSeries[] areas = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Area).ToArray();
            ChartLayoutSeries[] bars = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Bar).ToArray();
            ChartLayoutSeries[] lines = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Line).ToArray();
            if (areas.Length > 0) DrawAreas(canvas, plot, areas);
            if (bars.Length > 0) DrawBars(canvas, plot, bars);
            if (lines.Length > 0) DrawLines(canvas, plot, lines);
        }
        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        content = data.ToArray();
        return content.Length > 0;
    }

    private static IReadOnlyList<ChartLayoutSeries> GetSeries(ChartLayoutContent chart) => chart.Series.Count > 0 ? chart.Series : chart.Points.Count == 0 ? [] : [new ChartLayoutSeries { Name = chart.Title, Points = chart.Points }];

    /// <summary>返回可组合在同一笛卡尔坐标系中的系列类型。</summary>
    private static ChartKind GetSeriesKind(ChartLayoutSeries series, ChartKind chartKind) => series.Kind is ChartKind.Bar or ChartKind.Line or ChartKind.Area ? series.Kind.Value : chartKind;

    private static void DrawBars(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        int count = series.Max(item => item.Points.Count); float categoryWidth = plot.Width / Math.Max(1, count); float barWidth = Math.Max(1, (categoryWidth - 3) / series.Count);
        for (int s = 0; s < series.Count; s++) using (SKPaint paint = Paint(series[s], s, SKPaintStyle.Fill)) for (int p = 0; p < series[s].Points.Count; p++) { float h = (float)(Math.Abs(series[s].Points[p].Value) / maximum) * plot.Height; canvas.DrawRect(plot.Left + p * categoryWidth + 1 + s * barWidth, plot.Bottom - h, Math.Max(1, barWidth - 1), h, paint); }
    }

    private static void DrawLines(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint paint = Paint(series[s], s, SKPaintStyle.Stroke);
            paint.StrokeWidth = 2;
            using SKPath path = new();
            List<SKPoint> points = [];
            for (int p = 0; p < series[s].Points.Count; p++)
            {
                float x = plot.Left + p * plot.Width / Math.Max(1, series[s].Points.Count - 1);
                float y = plot.Bottom - (float)(Math.Abs(series[s].Points[p].Value) / maximum) * plot.Height;
                points.Add(new SKPoint(x, y));
                if (p == 0) path.MoveTo(x, y); else path.LineTo(x, y);
            }
            canvas.DrawPath(path, paint);
            if (!string.IsNullOrWhiteSpace(series[s].MarkerStyle) && !string.Equals(series[s].MarkerStyle, "None", StringComparison.OrdinalIgnoreCase))
            {
                paint.Style = SKPaintStyle.Fill;
                foreach (SKPoint point in points) DrawMarker(canvas, point, paint, series[s].MarkerStyle!);
            }
        }
    }

    /// <summary>绘制常用 FastReport 数据点标记；未知标记安全回退为圆形。</summary>
    private static void DrawMarker(SKCanvas canvas, SKPoint point, SKPaint paint, string markerStyle)
    {
        const float radius = 4;
        if (string.Equals(markerStyle, "Square", StringComparison.OrdinalIgnoreCase)) canvas.DrawRect(point.X - radius, point.Y - radius, radius * 2, radius * 2, paint);
        else if (string.Equals(markerStyle, "Diamond", StringComparison.OrdinalIgnoreCase))
        {
            using SKPath path = new();
            path.MoveTo(point.X, point.Y - radius); path.LineTo(point.X + radius, point.Y); path.LineTo(point.X, point.Y + radius); path.LineTo(point.X - radius, point.Y); path.Close();
            canvas.DrawPath(path, paint);
        }
        else canvas.DrawCircle(point, radius, paint);
    }

    private static void DrawPie(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutPoint> points, bool doughnut)
    {
        double total = points.Sum(point => Math.Abs(point.Value)); if (total <= 0) return;
        float size = Math.Min(plot.Width, plot.Height); SKRect oval = new(plot.MidX - size / 2, plot.MidY - size / 2, plot.MidX + size / 2, plot.MidY + size / 2); float start = -90;
        for (int i = 0; i < points.Count; i++) { float sweep = (float)(Math.Abs(points[i].Value) / total * 360); using SKPaint paint = new() { Color = Palette[i % Palette.Length], Style = SKPaintStyle.Fill, IsAntialias = true }; canvas.DrawArc(oval, start, sweep, true, paint); start += sweep; }
        if (doughnut)
        {
            using SKPaint hole = new() { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawCircle(plot.MidX, plot.MidY, size * 0.24f, hole);
        }
    }

    private static void DrawAreas(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint stroke = Paint(series[s], s, SKPaintStyle.Stroke);
            stroke.StrokeWidth = 2;
            using SKPaint fill = Paint(series[s], s, SKPaintStyle.Fill);
            fill.Color = fill.Color.WithAlpha(72);
            using SKPath areaPath = new();
            using SKPath linePath = new();
            int count = series[s].Points.Count;
            for (int p = 0; p < count; p++)
            {
                float x = count == 1 ? plot.MidX : plot.Left + p * plot.Width / (count - 1);
                float y = plot.Bottom - (float)(Math.Abs(series[s].Points[p].Value) / maximum) * plot.Height;
                if (p == 0) { areaPath.MoveTo(x, plot.Bottom); areaPath.LineTo(x, y); linePath.MoveTo(x, y); }
                else { areaPath.LineTo(x, y); linePath.LineTo(x, y); }
                if (p == count - 1) { areaPath.LineTo(x, plot.Bottom); areaPath.Close(); }
            }
            canvas.DrawPath(areaPath, fill);
            canvas.DrawPath(linePath, stroke);
        }
    }

    private static void DrawStackedBars(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        int count = series.Max(item => item.Points.Count);
        double[] totals = new double[count];
        for (int c = 0; c < count; c++) totals[c] = series.Sum(s => c < s.Points.Count ? Math.Abs(s.Points[c].Value) : 0);
        double maximum = Math.Max(1, totals.DefaultIfEmpty(1).Max());
        float categoryWidth = plot.Width / Math.Max(1, count);
        float barWidth = Math.Max(2, categoryWidth - 6);
        float[] baseline = new float[count];
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint paint = Paint(series[s], s, SKPaintStyle.Fill);
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                float h = (float)(Math.Abs(series[s].Points[c].Value) / maximum) * plot.Height;
                canvas.DrawRect(plot.Left + c * categoryWidth + 3, plot.Bottom - baseline[c] - h, barWidth, h, paint);
                baseline[c] += h;
            }
        }
    }

    private static void DrawHorizontalBars(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        int count = series.Max(item => item.Points.Count);
        float categoryHeight = plot.Height / Math.Max(1, count);
        float barHeight = Math.Max(1, (categoryHeight - 3) / series.Count);
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint paint = Paint(series[s], s, SKPaintStyle.Fill);
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                float w = (float)(Math.Abs(series[s].Points[c].Value) / maximum) * plot.Width;
                canvas.DrawRect(plot.Left, plot.Top + c * categoryHeight + 1 + s * barHeight, w, Math.Max(1, barHeight - 1), paint);
            }
        }
    }

    private static void DrawRadar(SKCanvas canvas, SKRect plot, IReadOnlyList<ChartLayoutSeries> series)
    {
        int axes = Math.Max(3, series.Max(item => item.Points.Count));
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        float radius = Math.Min(plot.Width, plot.Height) * 0.44f;
        using SKPaint grid = new() { Color = SKColor.Parse("#D0D7DE"), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
        for (int ring = 1; ring <= 3; ring++)
        {
            float r = radius * ring / 3f;
            using SKPath ringPath = new();
            for (int i = 0; i < axes; i++)
            {
                double angle = -Math.PI / 2 + (2 * Math.PI * i / axes);
                float x = plot.MidX + (float)(Math.Cos(angle) * r);
                float y = plot.MidY + (float)(Math.Sin(angle) * r);
                if (i == 0) ringPath.MoveTo(x, y); else ringPath.LineTo(x, y);
            }
            ringPath.Close();
            canvas.DrawPath(ringPath, grid);
        }
        for (int s = 0; s < series.Count; s++)
        {
            using SKPaint stroke = Paint(series[s], s, SKPaintStyle.Stroke);
            stroke.StrokeWidth = 2;
            using SKPaint fill = Paint(series[s], s, SKPaintStyle.Fill);
            fill.Color = fill.Color.WithAlpha(64);
            using SKPath path = new();
            for (int i = 0; i < axes; i++)
            {
                double val = i < series[s].Points.Count ? Math.Abs(series[s].Points[i].Value) : 0;
                float r = (float)(val / maximum) * radius;
                double angle = -Math.PI / 2 + (2 * Math.PI * i / axes);
                float x = plot.MidX + (float)(Math.Cos(angle) * r);
                float y = plot.MidY + (float)(Math.Sin(angle) * r);
                if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
            }
            path.Close();
            canvas.DrawPath(path, fill);
            canvas.DrawPath(path, stroke);
        }
    }

    private static SKPaint Paint(ChartLayoutSeries series, int index, SKPaintStyle style) => new() { Color = !string.IsNullOrWhiteSpace(series.Color) && SKColor.TryParse(series.Color, out SKColor color) ? color : Palette[index % Palette.Length], Style = style, IsAntialias = true };
}

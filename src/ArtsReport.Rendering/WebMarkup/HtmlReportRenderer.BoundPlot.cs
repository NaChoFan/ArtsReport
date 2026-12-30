using System.Globalization;
using System.Text;
using ArtsReport.Layout;

namespace ArtsReport.Rendering;

public sealed partial class HtmlReportRenderer
{
    /// <summary>将绑定系列的共享图元绘制为真实纵横比的矢量图，保留可复制、可打印的标签与未格式化的分类值。</summary>
    private static void AppendBoundPlot(StringBuilder builder, ChartLayoutContent chart, LayoutComponent component, BoundSeriesPlot plot)
    {
        static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        string id = "arts-chart-shade-" + builder.Length.ToString(CultureInfo.InvariantCulture);
        string label = string.IsNullOrWhiteSpace(chart.Title) ? component.SourceName : chart.Title;
        builder.Append($"<svg viewBox=\"0 0 {F(plot.Width)} {F(plot.Height)}\" preserveAspectRatio=\"xMidYMid meet\" role=\"img\"")
            .Append($" aria-label=\"{Encode(label)}\" data-chart-kind=\"{chart.Kind}\" font-family=\"Segoe UI, sans-serif\">");
        if (plot.Marks.OfType<BoundSeriesPlot.Shape>().Any(shape => shape.Shaded))
            builder.Append($"<defs><linearGradient id=\"{id}\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" x2=\"0\" y1=\"{F(plot.ShadeTop)}\" y2=\"{F(plot.ShadeBottom)}\">")
                .Append("<stop offset=\"0\" stop-color=\"#000000\" stop-opacity=\".39\"/><stop offset=\".5\" stop-color=\"#000000\" stop-opacity=\"0\"/>")
                .Append("<stop offset=\".5\" stop-color=\"#ffffff\" stop-opacity=\"0\"/><stop offset=\"1\" stop-color=\"#ffffff\" stop-opacity=\".54\"/></linearGradient></defs>");
        foreach (var mark in plot.Marks)
        {
            switch (mark)
            {
                case BoundSeriesPlot.Shape shape:
                    builder.Append("<path d=\"").Append(shape.Path).Append('"');
                    if (shape.Source is not null) Data(shape.Source);
                    if (shape.Stroke > 0) builder.Append($" fill=\"none\" stroke=\"{shape.Color}\" stroke-width=\"{F(shape.Stroke)}\"/>");
                    else if (shape.Shaded) builder.Append($" fill=\"url(#{id})\"/>");
                    else builder.Append($" fill=\"{shape.Color}\"/>");
                    break;
                case BoundSeriesPlot.Bar bar:
                    builder.Append($"<rect x=\"{F(bar.X)}\" y=\"{F(bar.Y)}\" width=\"{F(bar.Width)}\" height=\"{F(bar.Height)}\" fill=\"{bar.Color}\"");
                    Data(bar.Source);
                    builder.Append("/>");
                    break;
                case BoundSeriesPlot.Caption text:
                    builder.Append($"<text x=\"{F(text.X)}\" y=\"{F(text.Y)}\" text-anchor=\"{text.Align}\" font-size=\"{F(text.Size)}\" fill=\"#000000\">")
                        .Append(Encode(text.Text)).Append("</text>");
                    break;
            }
        }
        builder.Append("</svg>");

        void Data(ChartLayoutPoint point)
        {
            builder.Append(" data-chart-category=\"").Append(Encode(point.Category)).Append("\" data-chart-value=\"")
                .Append(point.Value.ToString("R", CultureInfo.InvariantCulture)).Append('"');
        }
    }
}

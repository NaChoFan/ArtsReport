using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>使用与PDF/PNG一致的回退字体和整形测量宽度及逐行垂直包络；不持有跨调用实例，可供服务器并发使用。</summary>
public sealed class SkiaReportTextMeasurer : IReportTextFontMetricsProvider, IReportRichTextMeasurer
{
    /// <inheritdoc/>
    public ReportFontMetrics MeasureFontMetrics(LayoutComponent style)
    {
        ArgumentNullException.ThrowIfNull(style);
        using var typeface = SkiaTextStyle.CreateTypeface(style);
        using SKFont font = new(typeface, (float)(Math.Max(1, style.FontSize ?? 10) * 25.4 / 72));
        var metrics = font.Metrics;
        return new() { Ascent = -metrics.Ascent, Descent = metrics.Descent, Leading = Math.Max(0, metrics.Leading) };
    }

    /// <inheritdoc/>
    public ReportFontMetrics MeasureFontMetrics(string text, LayoutComponent style)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        using var line = SkiaShapedTextLine.Create(text, style, (float)(Math.Max(1, style.FontSize ?? 10) * 25.4 / 72), SKColors.Black);
        return new() { Ascent = -line.Ascent, Descent = line.Descent, Leading = line.Leading };
    }

    /// <inheritdoc/>
    public IReadOnlyList<RichTextMeasuredLine> MeasureRichText(RichTextLayoutContent content, LayoutComponent style)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(style);
        if (!content.IsRtf || !content.ConvertRichText) throw new ArgumentException("真实富文本测量要求启用RTF转换。", nameof(content));
        using var block = SkiaRichTextBlock.Create(content, style, new() { UnitsPerPoint = 25.4f / 72,
            MaximumWidth = (float)style.Bounds.Width, PicturesInParagraph = content.PicturesInParagraph });
        return block.GetMeasuredLines();
    }

    /// <inheritdoc/>
    public double MeasureWidth(string text, LayoutComponent style)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        return SkiaShapedTextLine.MeasureWidth(text, style, (float)(Math.Max(1, style.FontSize ?? 10) * 25.4 / 72));
    }
}

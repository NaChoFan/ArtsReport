using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>RTF样式行的共享整形与绘制；PDF按磅、PNG按像素创建，不把样式文字降级成纯文本。</summary>
internal sealed partial class SkiaRichTextBlock : IDisposable
{
    private readonly List<RichLine> _lines;
    private readonly float _unitsPerPoint;

    private SkiaRichTextBlock(List<RichLine> lines, float unitsPerPoint) { _lines = lines; _unitsPerPoint = unitsPerPoint; }

    /// <summary>使用共享RTF解析器保留字体、字号、颜色和装饰；空行保留换行位置的样式，完全空的文档继承组件字体。</summary>
    internal static SkiaRichTextBlock Create(RichTextLayoutContent content, LayoutComponent component, SkiaRichTextOptions options)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);
        float unitsPerPoint = options.UnitsPerPoint;
        if (!float.IsFinite(unitsPerPoint) || unitsPerPoint <= 0) throw new ArgumentOutOfRangeException(nameof(unitsPerPoint), "字体单位比例必须为正有限值。");
        if (float.IsNaN(options.MaximumWidth) || options.MaximumWidth < 0) throw new ArgumentOutOfRangeException(nameof(options), "富文本可用宽度不能为负数或NaN。");
        if (content.MeasuredLines is { } measured) return FromMeasuredLines(measured, component, unitsPerPoint);
        RichTextLayoutContent input = new() { Content = content.Content, IsRtf = true, PicturesInParagraph = options.PicturesInParagraph };
        var visualLines = RichTextVisualLineBuilder.Build(input, options.MaximumWidth, runs =>
        {
            using var measuredLine = CreateLine(runs, component, unitsPerPoint);
            return new() { Width = measuredLine.Width, Height = measuredLine.Envelope.Height };
        });
        List<RichLine> lines = [];
        try
        {
            foreach (var visual in visualLines)
            {
                var line = CreateLine(visual.Runs, component, unitsPerPoint);
                line.Source.ParagraphIndex = visual.ParagraphIndex; lines.Add(line);
            }
            return new(lines, unitsPerPoint);
        }
        catch { foreach (var line in lines) line.Dispose(); throw; }
    }

    /// <summary>每行独立合并样式段的字体包络；显式RTF字号不受组件继承字号强制撑高。</summary>
    private static RichLine CreateLine(IReadOnlyList<RichTextLayoutRun> runs, LayoutComponent component, float scale)
    {
        if (runs.Count == 0) runs = [new()];
        List<RichSegment> segments = []; SkiaFontEnvelope envelope = new();
        try
        {
            foreach (var run in runs)
            {
                float size = (float)(run.FontSize ?? component.FontSize ?? 10) * scale;
                SKColor color = SKColor.TryParse(run.Foreground ?? component.Foreground, out var parsed) ? parsed : SKColors.Black;
                LayoutComponent style = new() { FontFamily = run.FontFamily ?? component.FontFamily,
                    Bold = run.Bold || component.Bold == true, Italic = run.Italic || component.Italic == true };
                // 保持既有PDF四空格TAB策略，避免缺字方框；不是完整RTF制表位布局。
                var shaped = SkiaShapedTextLine.Create(run.Text.Replace("\t", "    ", StringComparison.Ordinal), style, size, color);
                segments.Add(new(shaped, run.Underline, color, size, SKColor.TryParse(run.Background, out var background) ? background : null));
                envelope.Include(shaped.Ascent, shaped.Descent, shaped.Leading);
            }
            return new(segments, envelope, new() { Runs = runs.Select(run => run.WithText(run.Text)).ToList() });
        }
        catch { foreach (var segment in segments) segment.Line.Dispose(); throw; }
    }

    /// <summary>只绘制内容，裁剪/背景/组件边框仍由原导出器负责。</summary>
    internal void Draw(DrawingCanvas canvas, float left, float top, bool textAsPaths = false, ISkiaTextTypefaceResolver? fonts = null)
    {
        foreach (var line in _lines)
        {
            float x = left, baseline = top - line.Envelope.Ascent;
            // 先画全部字符底色再画字形，避免相邻Run的底色覆盖前一段越过前进宽度的墨迹。
            foreach (var segment in line.Segments)
            {
                if (segment.Background is SKColor background && segment.Line.Width > 0)
                {
                    using SKPaint fill = new() { Color = background, IsAntialias = false };
                    canvas.DrawRect(x, baseline + segment.Line.Ascent, segment.Line.Width,
                        -segment.Line.Ascent + segment.Line.Descent + segment.Line.Leading, fill);
                }
                x += segment.Line.Width;
            }
            x = left;
            foreach (var segment in line.Segments)
            {
                if (textAsPaths) segment.Line.DrawOutlines(canvas, x, baseline);
                else segment.Line.Draw(canvas, x, baseline, fonts);
                x += segment.Line.Width;
                if (segment.Underline && segment.Line.Width > 0)
                {
                    using SKPaint underline = new() { Color = segment.Color, StrokeWidth = Math.Max(.6f * _unitsPerPoint, segment.Size / 16), IsAntialias = true };
                    float y = baseline + Math.Max(_unitsPerPoint, segment.Size / 12);
                    canvas.DrawLine(x - segment.Line.Width, y, x, y, underline);
                }
            }
            top += line.Source.Height > 0 ? (float)(line.Source.Height * 72 / 25.4 * _unitsPerPoint) : line.Envelope.Height;
        }
    }

    /// <inheritdoc/>
    public void Dispose() { foreach (var line in _lines) line.Dispose(); }

    /// <summary>保存文字段的独立颜色、装饰和缩放字号。</summary>
    private sealed record RichSegment(SkiaShapedTextLine Line, bool Underline, SKColor Color, float Size, SKColor? Background);

    /// <summary>持有一个逻辑行的全部本机资源。</summary>
    private sealed record RichLine(IReadOnlyList<RichSegment> Segments, SkiaFontEnvelope Envelope, RichTextMeasuredLine Source) : IDisposable
    {
        /// <summary>最终各样式段实际绘制宽度总和，也是自动折行的度量依据。</summary>
        internal float Width => Segments.Sum(segment => segment.Line.Width);
        /// <inheritdoc/>
        public void Dispose() { foreach (var segment in Segments) segment.Line.Dispose(); }
    }
}

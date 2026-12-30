using ArtsReport.Core;
using ArtsReport.Layout;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Services;

/// <summary>WebAssembly浏览器Canvas测量适配器；不加载本机Skia，不缓存跨字体加载周期的宽度结果。</summary>
public sealed class BrowserReportTextMeasurer : IReportTextFontMetricsProvider, IReportRichTextMeasurer, IReportTextMeasurerPreparation
{
    private readonly IJSInProcessRuntime _javascript;

    /// <summary>创建仅用于浏览器WebAssembly同步互操作的测量器。</summary>
    /// <param name="javascript">当前浏览器运行时；不支持Blazor Server的异步远程互操作。</param>
    public BrowserReportTextMeasurer(IJSInProcessRuntime javascript)
    { ArgumentNullException.ThrowIfNull(javascript); _javascript = javascript; }

    /// <inheritdoc/>
    public async Task PrepareAsync(CancellationToken cancellationToken = default)
        => await PrepareFontsAsync(null, cancellationToken);

    /// <inheritdoc/>
    public async Task PrepareAsync(ReportDocument report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report); cancellationToken.ThrowIfCancellationRequested();
        await PrepareFontsAsync(BrowserReportFontFamilies.Collect(report, cancellationToken), cancellationToken);
    }

    /// <summary>单一异步错误通道；模板为空保留仅等待当前字体的原入口。</summary>
    private async Task PrepareFontsAsync(string[]? families, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _javascript.InvokeVoidAsync("artsReportText.prepare", cancellationToken, 15000, families);
        }
        catch (JSException exception)
        { throw new ReportLayoutException($"浏览器字体准备失败：{exception.Message}", exception); }
    }

    /// <inheritdoc/>
    public double MeasureWidth(string text, LayoutComponent style) => Measure(text, style).Width;

    /// <inheritdoc/>
    public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => MeasureFontMetrics(string.Empty, style);

    /// <inheritdoc/>
    public ReportFontMetrics MeasureFontMetrics(string text, LayoutComponent style)
    {
        var metrics = Measure(text, style);
        return new() { Ascent = metrics.Ascent, Descent = metrics.Descent, Leading = metrics.Leading };
    }

    /// <inheritdoc/>
    public IReadOnlyList<RichTextMeasuredLine> MeasureRichText(RichTextLayoutContent content, LayoutComponent style)
    {
        ArgumentNullException.ThrowIfNull(content); ArgumentNullException.ThrowIfNull(style);
        if (!content.IsRtf || !content.ConvertRichText) throw new ReportLayoutException("浏览器富文本测量要求启用RTF转换。");
        if (content.MeasuredLines is { } prepared) return prepared.Select(line => line.Clone()).ToArray();
        return RichTextVisualLineBuilder.Build(content, style.Bounds.Width, runs => MeasureRuns(runs, style))
            .Select(line => new RichTextMeasuredLine { Height = line.Height, ParagraphIndex = line.ParagraphIndex,
                Runs = line.Runs.Select(run => run.WithText(run.Text)).ToList() }).ToArray();
    }

    /// <summary>分别合并各样式段的字体包络。声明段落样式的 RTF 使用半英寸制表位，简单内联片段保持四空格策略。</summary>
    /// <param name="runs">同一候选行中的样式片段，每次自动折行后制表位重新从左端起算。</param>
    /// <param name="style">提供未指定的字体与字号。</param>
    /// <returns>毫米单位的整行前进量和行框高度。</returns>
    private RichTextLineMetrics MeasureRuns(IReadOnlyList<RichTextLayoutRun> runs, LayoutComponent style)
    {
        if (runs.Count == 0) runs = [new()];
        double width = 0, ascent = 0, descent = 0, leading = 0, paragraphHeight = 0;
        foreach (var run in runs)
        {
            LayoutComponent resolved = new() { FontFamily = run.FontFamily ?? style.FontFamily, FontSize = run.FontSize ?? style.FontSize,
                Bold = run.Bold || style.Bold, Italic = run.Italic || style.Italic };
            bool paragraph = run.ParagraphAlignment is not null;
            // 浏览器返回的是整数像素的字形包络。原生单倍段落行距还包括约 0.35 em 的上下留量。
            if (paragraph) paragraphHeight = Math.Max(paragraphHeight, (resolved.FontSize ?? 10) * 25.4 / 72 * 1.35);
            string[] parts = paragraph ? run.Text.Split('\t') : [run.Text.Replace("\t", "    ", StringComparison.Ordinal)];
            for (int index = 0; index < parts.Length; index++)
            {
                if (index > 0) width = (Math.Floor(width / 12.7 + 1e-9) + 1) * 12.7;
                var metrics = Measure(parts[index], resolved);
                width += metrics.Width;
                ascent = Math.Max(ascent, metrics.Ascent);
                descent = Math.Max(descent, metrics.Descent);
                leading = Math.Max(leading, metrics.Leading);
            }
        }
        return new() { Width = width, Height = Math.Max(paragraphHeight, ascent + descent + leading) };
    }

    /// <summary>将字体加载/浏览器能力错误转换为既有布局错误通道，保留原始异常供宿主诊断。</summary>
    private BrowserTextMetrics Measure(string text, LayoutComponent style)
    {
        ArgumentNullException.ThrowIfNull(text); ArgumentNullException.ThrowIfNull(style);
        double size = Math.Max(1, style.FontSize ?? 10);
        if (!double.IsFinite(size)) throw new ReportLayoutException("浏览器字体字号必须为有限值。");
        BrowserTextMetrics metrics;
        try
        {
            metrics = _javascript.Invoke<BrowserTextMetrics>("artsReportText.measure", text, new
            { FontFamily = style.FontFamily ?? "Microsoft YaHei", FontSize = size, Bold = style.Bold, Italic = style.Italic });
        }
        catch (JSException exception) { throw new ReportLayoutException($"浏览器字体测量失败：{exception.Message}", exception); }
        if (metrics is null || new[] { metrics.Width, metrics.Ascent, metrics.Descent, metrics.Leading }.Any(value => !double.IsFinite(value) || value < 0)
            || !double.IsFinite(metrics.Ascent + metrics.Descent + metrics.Leading) || metrics.Ascent + metrics.Descent + metrics.Leading <= 0)
            throw new ReportLayoutException("浏览器字体测量返回了非法毫米指标。");
        return metrics;
    }

    /// <summary>浏览器互操作的毫米结果；显式公开可序列化属性，供WASM保留元数据。</summary>
    public sealed class BrowserTextMetrics
    {
        /// <summary>整串前进宽度，毫米。</summary>
        public double Width { get; set; }
        /// <summary>基线向上的非负毫米距离。</summary>
        public double Ascent { get; set; }
        /// <summary>基线向下的非负毫米距离。</summary>
        public double Descent { get; set; }
        /// <summary>最小字号行框的非负补充留白，不冒充浏览器未公开的字体Leading。</summary>
        public double Leading { get; set; }
    }
}

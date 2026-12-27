using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace ArtsReport.Tests.Text;

/// <summary>自动尺寸真实字体入口、测量单位及异常边界回归。</summary>
public sealed class ReportTextMeasurementTests
{
    /// <summary>宽度取最长显式行，使用最终内联样式，保留源模板与单次表达式求值。</summary>
    [Fact]
    public async Task AutoWidthMeasuresResolvedLinesWithFinalStyle()
    {
        TextObject text = new() { Text = "[Parameters.Title]", AutoWidth = true, Width = 10, Height = 5,
            FontFamily = "Arial", FontSize = 18, Bold = true, Italic = true };
        List<string> measured = []; int evaluated = 0;
        var result = await Layout(text, new() { TextMeasurer = new Probe((line, style) =>
        {
            measured.Add(line); Assert.Equal("Arial", style.FontFamily); Assert.Equal(18, style.FontSize);
            Assert.True(style.Bold); Assert.True(style.Italic); return line.Length * 3;
        }), EvaluateExpression = (_, _) => { evaluated++; return "AB\r\nC"; } });
        Assert.Equal(6.5, result.Bounds.Width); Assert.Equal(new[] { "AB", "C" }, measured);
        Assert.Equal(1, evaluated); Assert.Equal(10, text.Width);
    }

    /// <summary>真实整串宽度参与自动高度，完整Unicode文本元素不拆成代理或组合字片段。</summary>
    [Fact]
    public async Task MeasuredWrappingKeepsUnicodeElementsAndExplicitBlankLines()
    {
        TextObject text = new() { Text = "a\u0301b\r\n\r\n", Width = 1, Height = 1, CanGrow = true, FontSize = 10, WordWrap = true };
        var result = await Layout(text, new() { TextMeasurer = new Probe((line, _) => System.Globalization.StringInfo.ParseCombiningCharacters(line).Length) });
        Assert.Equal(4 * 10 * .3527777778 * 1.2, result.Bounds.Height, 6);
    }

    /// <summary>测量回调不得发布非法几何；检查负数、NaN及无穷，而非等待分页端异常。</summary>
    [Theory]
    [InlineData(-1d)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public async Task InvalidMeasurementsAreRejected(double width)
    {
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(new() { Text = "x", AutoWidth = true },
            new() { TextMeasurer = new Probe((_, _) => width) }));
    }

    /// <summary>回调中触发取消后不能返回成功布局；宿主字体异常也不得静默转为估算。</summary>
    [Fact]
    public async Task CancellationAndProviderFailureRemainVisible()
    {
        using CancellationTokenSource cancellation = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Layout(new() { Text = "x", AutoWidth = true },
            new() { TextMeasurer = new Probe((_, _) => { cancellation.Cancel(); return 2; }) }, cancellation.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Layout(new() { Text = "x", AutoWidth = true },
            new() { TextMeasurer = new Probe((_, _) => throw new InvalidOperationException("字体失败")) }));
    }

    /// <summary>Skia按毫米整串测量，字号加倍时实际宽度加倍，空串宽度为零。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, true)]
    public void SkiaMetricsMatchSelectedTypeface(bool bold, bool italic)
    {
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 12, Bold = bold, Italic = italic };
        var measurer = new SkiaReportTextMeasurer();
        using var typeface = SKTypeface.FromFamilyName("Arial", bold ? SKFontStyle.BoldItalic : SKFontStyle.Normal) ?? SKTypeface.Default;
        // Export.Common仍以Skia 2.88编译；测试引用的3.x兼容入口需要局部关闭过时提示，保持实际后端度量一致。
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = typeface, TextSize = (float)(12 * 25.4 / 72) };
        using SKShaper shaper = new(typeface);
        double width = measurer.MeasureWidth("AV Wide", style);
        Assert.Equal(shaper.Shape("AV Wide", paint).Width, width, 5); Assert.True(width > 0);
#pragma warning restore CS0618
        style.FontSize = 24; Assert.Equal(width * 2, measurer.MeasureWidth("AV Wide", style), 4);
        Assert.Equal(0, measurer.MeasureWidth(string.Empty, style));
    }

    private static async Task<LayoutComponent> Layout(TextObject text, ReportLayoutOptions options, CancellationToken token = default)
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components = [text] }] }] };
        var result = await new ReportLayoutEngine().LayoutAsync(report, options, token);
        return Assert.Single(result.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
    }

    /// <summary>Web预览选项透传宿主测量策略，不在预览端重新猜测自动宽度。</summary>
    [Fact]
    public async Task WebPreviewForwardsMeasurer()
    {
        int calls = 0;
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle,
            Components = [new TextObject { Text = "preview", AutoWidth = true, Width = 10, Height = 5 }] }] }] };
        await new ArtsReport.Viewer.Web.WebReportPreviewService().PreviewAsync(report,
            new() { TextMeasurer = new Probe((_, _) => { calls++; return 20; }) });
        Assert.Equal(1, calls);
    }

    private sealed class Probe(Func<string, LayoutComponent, double> measure) : IReportTextMeasurer
    {
        public double MeasureWidth(string text, LayoutComponent style) => measure(text, style);
    }

    /// <summary>Skia指标与相同字体实例的原始毫米值一致，符号转换明确，字号加倍时垂直距离加倍。</summary>
    [Fact]
    public void SkiaVerticalMetricsUseRealFontDistances()
    {
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 12, Bold = true, Italic = true };
        var provider = new SkiaReportTextMeasurer(); var actual = provider.MeasureFontMetrics(style);
        using var typeface = SKTypeface.FromFamilyName("Arial", SKFontStyle.BoldItalic) ?? SKTypeface.Default;
        using SKFont font = new(typeface, (float)(12 * 25.4 / 72)); var expected = font.Metrics;
        Assert.Equal(-expected.Ascent, actual.Ascent, 6); Assert.Equal(expected.Descent, actual.Descent, 6);
        Assert.Equal(Math.Max(0, expected.Leading), actual.Leading, 6); Assert.True(actual.Ascent + actual.Descent > 0);
        style.FontSize = 24; var doubled = provider.MeasureFontMetrics(style);
        Assert.Equal(actual.Ascent * 2, doubled.Ascent, 5); Assert.Equal(actual.Descent * 2, doubled.Descent, 5);
    }

    /// <summary>垂直指标错误不能退回估算或污染分页；零总高度、非法距离与溢出都明确拒绝。</summary>
    [Theory]
    [InlineData(-1d, 1d, 0d)] [InlineData(double.NaN, 1d, 0d)]
    [InlineData(1d, double.PositiveInfinity, 0d)] [InlineData(0d, 0d, 0d)]
    [InlineData(double.MaxValue, double.MaxValue, 0d)]
    public void InvalidVerticalMetricsAreRejected(double ascent, double descent, double leading)
    {
        Assert.Throws<ReportLayoutException>(() => ReportTextMeasurement.MeasureLineHeight(new(),
            new() { TextMeasurer = new MetricsProbe(() => new() { Ascent = ascent, Descent = descent, Leading = leading }) }));
    }

    /// <summary>垂直回调中取消会在返回前观察到；宿主异常不被吞掉。</summary>
    [Fact]
    public void VerticalMetricsCancellationAndFailureRemainVisible()
    {
        using CancellationTokenSource cancellation = new();
        Assert.ThrowsAny<OperationCanceledException>(() => ReportTextMeasurement.MeasureLineHeight(new(),
            new() { RuntimeCancellationToken = cancellation.Token, TextMeasurer = new MetricsProbe(() =>
            { cancellation.Cancel(); return new() { Ascent = 1, Descent = 1 }; }) }));
        Assert.Throws<InvalidOperationException>(() => ReportTextMeasurement.MeasureLineHeight(new(),
            new() { TextMeasurer = new MetricsProbe(() => throw new InvalidOperationException("字体失败")) }));
    }

    private sealed class MetricsProbe(Func<ReportFontMetrics> metrics) : IReportFontMetricsProvider
    {
        public double MeasureWidth(string text, LayoutComponent style) => text.Length;
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => metrics();
    }
}

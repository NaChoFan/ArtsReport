using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Scripting;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace ArtsReport.Tests.Text;

/// <summary>布局推荐行高与表格实际绘制行距必须来自相同字体指标，而不是主字体估算或固定字号倍率。</summary>
public sealed class FontAwareLineHeightTests
{
    /// <summary>通过生产绘制入口比较三行真实像素，覆盖PDF字号倍率与PNG遗漏Leading的两条旧路径。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task TableLineSpacingMatchesActualFontMetrics(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 45, 40), FontFamily = "Arial", FontSize = 18,
            Foreground = "#000000", BorderLines = ReportBorderLines.None,
            Content = new TableLayoutContent { ColumnWidths = [45], Rows = [new() { Height = 40, Cells = [new()
            { Text = "H\nH\nH", Padding = new(), WordWrap = false, BorderLines = ReportBorderLines.None }] }] } };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 50, Height = 45, Bands = [new() { Components = [component] }] }] };
        using SKBitmap actual = png ? SKBitmap.Decode((await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content) : new(200, 200);
        if (!png) { using SKCanvas output = new(actual); output.Clear(SKColors.White); SkiaPdfWriter.DrawComponent(output, component, SKPoint.Empty); output.Flush(); }
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = png ? 24 : 18, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        float baseline = -paint.FontMetrics.Ascent;
        for (int line = 0; line < 3; line++) { canvas.DrawShapedText(shaper, "H", 0, baseline, paint); baseline += paint.FontSpacing; }
        canvas.Flush();
#pragma warning restore CS0618
        Assert.Contains(actual.Pixels, color => color.Red < 128);
        for (int y = 0; y < 100; y++) for (int x = 0; x < 100; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>真实缺字回退的各项最大指标合并为共同基线包络，空行回到主字体，不复用上一行字体。</summary>
    [Fact]
    public void TextMetricsMergeActualFallbackEnvelope()
    {
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 18 };
        using var primary = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using SKFont primaryFont = new(primary, (float)(18 * 25.4 / 72));
        string? candidate = null;
        foreach (string text in new[] { "中", "😀", "अ" })
        {
            int point = System.Text.Rune.GetRuneAt(text, 0).Value;
            using var fallback = SKFontManager.Default.MatchCharacter(primary.FamilyName, SKFontStyle.Normal, ["en", "zh-Hans"], point);
            if (!primaryFont.ContainsGlyph(point) && fallback is not null) { candidate = text; break; }
        }
        Assert.NotNull(candidate);
        using var selected = SKFontManager.Default.MatchCharacter(primary.FamilyName, SKFontStyle.Normal, ["en", "zh-Hans"], System.Text.Rune.GetRuneAt(candidate, 0).Value)!;
        using SKFont fallbackFont = new(selected, primaryFont.Size);
        var a = primaryFont.Metrics; var b = fallbackFont.Metrics;
        var provider = new SkiaReportTextMeasurer(); var actual = provider.MeasureFontMetrics("A" + candidate, style);
        Assert.Equal(Math.Max(-a.Ascent, -b.Ascent), actual.Ascent, 5);
        Assert.Equal(Math.Max(a.Descent, b.Descent), actual.Descent, 5);
        Assert.Equal(Math.Max(0, Math.Max(a.Leading, b.Leading)), actual.Leading, 5);
        var empty = provider.MeasureFontMetrics(string.Empty, style); var plain = provider.MeasureFontMetrics(style);
        Assert.Equal(plain.Ascent, empty.Ascent, 5); Assert.Equal(plain.Descent, empty.Descent, 5); Assert.Equal(plain.Leading, empty.Leading, 5);
    }

    /// <summary>实际传入折行后的每一行，保留空行与末尾空行；合并不足量仍只补到末行。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MatrixMeasuresIndividualResolvedLines(bool wrap)
    {
        var report = await ReadMatrix(); var matrix = Matrix(report);
        var corner = matrix.Appearance!.Headers[0].RowHeaders[0]; corner.Padding = new(); corner.WordWrap = wrap;
        corner.Text = wrap ? "abcd" : "A\nTall\n\n";
        if (wrap) foreach (var size in matrix.ColumnSizes!.RowHeaders) { size.Width = 1; size.AutoSize = false; }
        TextProbe provider = new(text => new() { Ascent = text switch { "A" or "ab" => 2, "Tall" => 8, "cd" => 5, "" => 3, _ => 1 } });
        var table = Table(await Layout(report, provider));
        Assert.Equal(wrap ? 7 : 16, table.Rows.Take(2).Sum(row => row.Height), 6);
        Assert.Equal(2, table.Rows[0].Height, 6);
        Assert.Contains(wrap ? "ab" : "Tall", provider.Lines);
        Assert.DoesNotContain(corner.Text, provider.Lines);
        Assert.Equal(6, matrix.Appearance.Headers[0].Height, 6); Assert.Equal(2, corner.RowSpan);
    }

    /// <summary>逐行垂直测量只在完整布局发生；四页横纵复制不得重测或重复业务数值。</summary>
    [Fact]
    public async Task TextMetricsAreNotRepeatedDuringMatrixPagination()
    {
        var report = await ReadMatrix(); var matrix = Matrix(report); matrix.HorizontalPagination = true;
        var corner = matrix.Appearance!.Headers[0].RowHeaders[0]; corner.Text = "A\nTall\n\n"; corner.Padding = new(); corner.WordWrap = false;
        TextProbe baselineProvider = new(_ => new() { Ascent = 3 }); var complete = Table(await Layout(report, baselineProvider));
        var settings = report.Pages[0].Settings;
        settings.Width = complete.ColumnWidths.Take(complete.HeaderColumnCount).Sum() + complete.ColumnWidths.Skip(complete.HeaderColumnCount).Max() + settings.LeftMargin + settings.RightMargin + .001;
        settings.Height = complete.Rows.Take(complete.HeaderRowCount).Sum(row => row.Height) + complete.Rows.Skip(complete.HeaderRowCount).Max(row => row.Height) + settings.TopMargin + settings.BottomMargin + .001;
        TextProbe provider = new(_ => new() { Ascent = 3 }); var layout = await Layout(report, provider);
        Assert.Equal(4, layout.Pages.Count); Assert.Equal(baselineProvider.Lines, provider.Lines);
        Assert.Equal(new[] { 1d, 2d, 3d, 4d }, layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .SelectMany(component => Assert.IsType<TableLayoutContent>(component.Content).Rows).SelectMany(row => row.Cells)
            .Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
    }

    /// <summary>逐文本能力也经过同一非法数值校验，不能绕过旧主字体接口的安全边界。</summary>
    [Theory]
    [InlineData(-1d, 1d)] [InlineData(double.NaN, 1d)] [InlineData(1d, double.PositiveInfinity)]
    [InlineData(0d, 0d)] [InlineData(double.MaxValue, double.MaxValue)]
    public void InvalidTextMetricsAreRejected(double ascent, double descent)
        => Assert.Throws<ReportLayoutException>(() => ReportTextMeasurement.MeasureLineHeight("text", new(), new()
        { TextMeasurer = new TextProbe(_ => new() { Ascent = ascent, Descent = descent }) }));

    /// <summary>本次实际文字回调触发的取消与错误不被吞掉或回退为主字体结果。</summary>
    [Fact]
    public void TextMetricsCancellationAndFailureRemainVisible()
    {
        using CancellationTokenSource cancellation = new();
        Assert.ThrowsAny<OperationCanceledException>(() => ReportTextMeasurement.MeasureLineHeight("text", new(), new()
        { RuntimeCancellationToken = cancellation.Token, TextMeasurer = new TextProbe(_ => { cancellation.Cancel(); return new() { Ascent = 1 }; }) }));
        Assert.Throws<InvalidOperationException>(() => ReportTextMeasurement.MeasureLineHeight("text", new(), new()
        { TextMeasurer = new TextProbe(_ => throw new InvalidOperationException("字体回退失败")) }));
        Assert.Throws<ReportLayoutException>(() => ReportTextMeasurement.MeasureLineHeight("text", new(), new()
        { TextMeasurer = new TextProbe(_ => null!) }));
    }

    /// <summary>真实Skia回退指标进入Matrix合并行高，并非仅测试替身接口；尾部空行单独使用主字体。</summary>
    [Fact]
    public async Task MatrixUsesRealFallbackMetricsForEachLine()
    {
        var report = await ReadMatrix(); var corner = Matrix(report).Appearance!.Headers[0].RowHeaders[0];
        corner.Text = "A中\nA中\n"; corner.FontFamily = "Arial"; corner.FontSize = 18; corner.Padding = new(); corner.WordWrap = false;
        SkiaReportTextMeasurer provider = new(); var table = Table(await Layout(report, provider));
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 18 };
        double Height(string text) { var metrics = provider.MeasureFontMetrics(text, style); return metrics.Ascent + metrics.Descent + metrics.Leading; }
        Assert.Equal(2 * Height("A中") + Height(string.Empty), table.Rows.Take(2).Sum(row => row.Height), 5);
        Assert.Equal(new[] { 1d, 2d, 3d, 4d }, table.Rows.SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        Assert.Equal(6, Matrix(report).Appearance!.Headers[0].Height, 6);
    }

    /// <summary>SVG保持可编辑文字，但显式表格行的实际y坐标间距也消费相同字体指标。</summary>
    [Fact]
    public async Task SvgTableLinesIncludeRecommendedLeading()
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 45, 40), FontFamily = "Arial", FontSize = 18,
            Content = new TableLayoutContent { ColumnWidths = [45], Rows = [new() { Height = 40, Cells = [new()
            { Text = "H\nH\nH", Padding = new(), WordWrap = false, BorderLines = ReportBorderLines.None }] }] } };
        var result = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 50, Height = 45, Bands = [new() { Components = [component] }] }] } });
        var spans = XDocument.Parse(Encoding.UTF8.GetString(result.Content)).Descendants(XName.Get("tspan", "http://www.w3.org/2000/svg")).ToArray();
        Assert.Equal(3, spans.Length);
        var metrics = new SkiaReportTextMeasurer().MeasureFontMetrics("H", component);
        double advance = (metrics.Ascent + metrics.Descent + metrics.Leading) * 96 / 25.4;
        for (int index = 0; index < 3; index++)
            Assert.InRange(double.Parse(spans[index].Attribute("y")!.Value, CultureInfo.InvariantCulture), advance * index - .001, advance * index + .001);
        var resolved = Assert.IsType<TextLayoutContent>(TableCellStyleResolver.Resolve(component, new()).Content);
        Assert.True(resolved.UseFontMetricsLineHeight);
        resolved.LineHeight = 2;
        Assert.Equal(36, SkiaPdfWriter.GetLineAdvance(new() { FontSize = 18, Content = resolved }, 99));
    }

    private static MatrixObject Matrix(ReportDocument report) => Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
    private static TableLayoutContent Table(ReportLayoutDocument layout) => Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
    private static async Task<ReportDocument> ReadMatrix()
    {
        using var source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(source, new()); Matrix(report).AutoSize = true;
        report.Pages[0].Settings.Width = 300; report.Pages[0].Settings.Height = 300; return report;
    }
    private static Task<ReportLayoutDocument> Layout(ReportDocument report, IReportTextMeasurer provider)
    {
        List<ReportDataRow> rows = []; int value = 0;
        foreach (string row in new[] { "one", "two" }) foreach (string column in new[] { "x", "y" })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = "p", ["Q"] = row, ["C1"] = "X", ["C2"] = column, ["V"] = ++value }));
        ReportExecutionContext context = new(); context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, TextMeasurer = provider,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
    /// <summary>若生产路径误调用不带文本的旧接口直接失败，验证按实际行测量不是空壳接口。</summary>
    private sealed class TextProbe(Func<string, ReportFontMetrics> measure) : IReportTextFontMetricsProvider
    {
        internal List<string> Lines { get; } = [];
        public double MeasureWidth(string text, LayoutComponent style) => text.Length;
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => throw new InvalidOperationException("本门禁要求实际逐行文字。");
        public ReportFontMetrics MeasureFontMetrics(string text, LayoutComponent style) { Lines.Add(text); return measure(text); }
    }
}

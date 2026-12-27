using ArtsReport.Export.Common;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Scripting;
using System.Text;
using System.Xml.Linq;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace ArtsReport.Tests.Text;

/// <summary>实际复杂文字整形宽度必须进入自动尺寸，不能用未整形的字形累计值代替。</summary>
public sealed class ShapedTextMeasurementTests
{
    /// <summary>与实际HarfBuzz结果比较，阿拉伯连写足以暴露主字体直接MeasureText的宽度偏差。</summary>
    [Fact]
    public void ArabicWidthMatchesShapedGlyphs()
    {
        const string text = "السلام عليكم";
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 18 };
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = (float)(18 * 25.4 / 72) };
        double shaped = shaper.Shape(text, paint).Width;
        Assert.True(Math.Abs(shaped - paint.MeasureText(text)) > .1, "回归文本应能区分整形前后宽度。");
#pragma warning restore CS0618
        Assert.Equal(shaped, new SkiaReportTextMeasurer().MeasureWidth(text, style), 5);
    }

    /// <summary>缺字时实际系统回退字体的整形宽度生效，不能继续累计主字体的缺字方框。</summary>
    [Fact]
    public void MissingGlyphUsesFallbackTypefaceWidth()
    {
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 18 };
        using var primary = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using SKFont font = new(primary, 18);
        string? candidate = null;
        foreach (string text in new[] { "中", "😀", "अ" })
        {
            int codePoint = text.EnumerateRunes().Single().Value;
            using var fallback = SKFontManager.Default.MatchCharacter(primary.FamilyName, SKFontStyle.Normal, ["en", "zh-Hans"], codePoint);
            if (!font.ContainsGlyph(codePoint) && fallback is not null) { candidate = text; break; }
        }
        Assert.NotNull(candidate);
        using var selected = SKFontManager.Default.MatchCharacter(primary.FamilyName, SKFontStyle.Normal, ["en", "zh-Hans"], candidate.EnumerateRunes().Single().Value)!;
        using SKShaper shaper = new(selected);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = selected, TextSize = (float)(18 * 25.4 / 72) };
        Assert.Equal(shaper.Shape(candidate, paint).Width, new SkiaReportTextMeasurer().MeasureWidth(candidate, style), 5);
#pragma warning restore CS0618
    }

    /// <summary>PNG真实导出像素与直接HarfBuzz绘制一致，防止测量修复但位图继续输出分离字形。</summary>
    [Fact]
    public async Task PngArabicInkMatchesDirectShaping()
    {
        const string text = "السلام عليكم";
        LayoutComponent component = new() { Bounds = new(0, 0, 45, 12), FontFamily = "Arial", FontSize = 18,
            Foreground = "#000000", BorderLines = ReportBorderLines.None,
            Content = new TextLayoutContent { Text = text, Padding = new(), WordWrap = false } };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 50, Height = 20, Bands = [new() { Components = [component] }] }] };
        using var actual = SKBitmap.Decode((await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = 24, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        canvas.DrawShapedText(shaper, text, 0, -paint.FontMetrics.Ascent, paint); canvas.Flush();
#pragma warning restore CS0618
        Assert.Contains(actual.Pixels, color => color.Red < 128);
        for (int y = 0; y < 60; y++) for (int x = 0; x < actual.Width; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>整形后能放在同一行的文本不应按未整形宽度拆行；检查SVG实际文本节点。</summary>
    [Fact]
    public async Task SvgWrapUsesShapedWidth()
    {
        const string text = "السلام عليكم";
        LayoutComponent component = new() { Bounds = new(0, 0, 28, 30), FontFamily = "Arial", FontSize = 18,
            BorderLines = ReportBorderLines.None, Content = new TextLayoutContent { Text = text, Padding = new(), WordWrap = true } };
        var output = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 50, Height = 40, Bands = [new() { Components = [component] }] }] } });
        var span = Assert.Single(XDocument.Parse(Encoding.UTF8.GetString(output.Content)).Descendants(XName.Get("tspan", "http://www.w3.org/2000/svg")));
        Assert.Equal(text, span.Value);
    }

    /// <summary>原生Matrix角区自动尺寸消费真实整形宽度，合并补差仅修改运行几何，原聚合和源模板不变。</summary>
    [Fact]
    public async Task MatrixAutoWidthUsesShapedCornerText()
    {
        using var source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(source, new());
        // 此门禁比较完整运行几何；小纸面容量由独立横纵分页测试验证。
        report.Pages[0].Settings.Width = 300; report.Pages[0].Settings.Height = 300;
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]); matrix.AutoSize = true;
        matrix.FontFamily = "Arial"; matrix.FontSize = 18;
        var corner = matrix.Appearance!.Headers[0].RowHeaders[0]; corner.Text = "السلام عليكم";
        corner.FontFamily = "Arial"; corner.FontSize = 18; corner.Padding = new(); corner.WordWrap = false;
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["P"] = "p", ["Q"] = "q", ["C1"] = "X", ["C2"] = "x", ["V"] = 7 })]));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, TextMeasurer = new SkiaReportTextMeasurer(),
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        double width = new SkiaReportTextMeasurer().MeasureWidth(corner.Text, new() { FontFamily = "Arial", FontSize = 18 });
        Assert.Equal(width, table.ColumnWidths.Take(2).Sum(), 5);
        Assert.Equal(7, Assert.Single(table.Rows.SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null)).NumericValue);
        Assert.Equal(6, matrix.Appearance.Headers[0].Height, 6); Assert.Equal(2, corner.ColumnSpan);
    }
}

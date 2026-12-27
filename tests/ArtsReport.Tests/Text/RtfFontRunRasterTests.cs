using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using ArtsReport.Compatibility.FastReport;
using System.Text;
using System.Xml.Linq;

namespace ArtsReport.Tests.Text;

/// <summary>真实RTF混合字体、多色和不同字号行的像素回归，不通过仅检查解析Run代替绘制验收。</summary>
public sealed class RtfFontRunRasterTests
{
    /// <summary>字符底色覆盖有宽度的空格但不填满组件；先画底色后画字，cb0后的字符保持透明。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CharacterBackgroundMatchesManualRaster(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontSize = 18, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1{\fonttbl\f0 Arial;}{\colortbl;\red255\green255\blue0;}\f0\fs36\highlight1 H \cb0 H}" } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default; using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = png ? 24 : 18, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        float width = shaper.Shape("H ", paint).Width;
        using (SKPaint fill = new() { Color = SKColors.Yellow, IsAntialias = false }) canvas.DrawRect(0, 0, width, paint.FontSpacing, fill);
        canvas.DrawShapedText(shaper, "H ", 0, -paint.FontMetrics.Ascent, paint); canvas.DrawShapedText(shaper, "H", width, -paint.FontMetrics.Ascent, paint);
#pragma warning restore CS0618
        canvas.Flush(); Assert.Contains(actual.Pixels, pixel => pixel.Red > 200 && pixel.Green > 200 && pixel.Blue < 32);
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>被选颜色表的空索引和省略通道应实际绘出蓝/绿两行，不受ANSI副本影响。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SelectedColorTableReachesActualRaster(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontSize = 18, Foreground = "#FF0000", BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1{\fonttbl\f0 Arial;}{\upr{{\colortbl;\red255\green0\blue0;}}{\*\ud{\colortbl;;\blue255;\green128;}}}\f0\fs36\cf2 H\par\cf3 H}" } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default; using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = png ? 24 : 18, Color = SKColors.Blue, IsAntialias = true, SubpixelText = true };
        canvas.DrawShapedText(shaper, "H", 0, -paint.FontMetrics.Ascent, paint); paint.Color = SKColors.Green;
        canvas.DrawShapedText(shaper, "H", 0, paint.FontSpacing - paint.FontMetrics.Ascent, paint);
#pragma warning restore CS0618
        canvas.Flush(); Assert.Contains(actual.Pixels, pixel => pixel.Blue > 128 && pixel.Red < 128);
        Assert.Contains(actual.Pixels, pixel => pixel.Green is > 32 and < 200 && pixel.Red < 128);
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>双分支布局实际绘制与只保留Unicode分支相同，ANSI副本或其样式不得进入PDF/PNG。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnicodeAlternativeMatchesSelectedBranchRaster(bool png)
    {
        LayoutComponent Component(string text) => new() { Bounds = new(0, 0, 90, 90), FontSize = 18, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1{\fonttbl\f0 Arial;}\f0\fs36 " + text + "}" } };
        using var actual = await Render(Component(@"{\upr{\b\fs72 WRONG}{\*\ud \i HHiW}}"), png);
        using var expected = await Render(Component(@"{\i HHiW}"), png);
        Assert.Contains(actual.Pixels, pixel => pixel.Red < 128);
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>大字号段后的细字号正文按自身基线绘制，不能被上一段的空继承Run撑高。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SmallerParagraphUsesItsOwnBaseline(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontFamily = "Arial", FontSize = 6, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1{\fonttbl\f0 Arial;}\f0\fs48 H\par\fs12 H}" } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default; using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint large = new() { Typeface = face, TextSize = png ? 32 : 24, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        using SKPaint small = new() { Typeface = face, TextSize = png ? 8 : 6, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        canvas.DrawShapedText(shaper, "H", 0, -large.FontMetrics.Ascent, large);
        canvas.DrawShapedText(shaper, "H", 0, large.FontSpacing - small.FontMetrics.Ascent, small);
#pragma warning restore CS0618
        canvas.Flush();
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>编码字体名称必须选中与正常名称相同的字体，默认Arial不能吞掉显式Courier New选择。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task EncodedFontNameMatchesLiteralFontRaster(bool png)
    {
        LayoutComponent Component(string name) => new() { Bounds = new(0, 0, 90, 90), FontFamily = "Arial", FontSize = 18, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1{\fonttbl\f0 " + name + @";}\f0\fs36 HHiW}" } };
        using var actual = await Render(Component(@"\'43\'6f\'75\'72\'69\'65\'72 New"), png);
        using var expected = await Render(Component("Courier New"), png);
        Assert.Contains(actual.Pixels, pixel => pixel.Red < 128);
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>旧GBK字节与等价Unicode RTF应绘制相同中文字形，覆盖PDF/PNG两条真实绘制路径。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacyCodePageMatchesUnicodeRaster(bool png)
    {
        const string prefix = @"{\rtf1\ansi\ansicpg936{\fonttbl{\f0 Arial;}}\f0\fs36 ";
        LayoutComponent Component(string text) => new() { Bounds = new(0, 0, 90, 90), FontSize = 18, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = prefix + text + "}" } };
        using var actual = await Render(Component(@"\'d6\'d0\'ce\'c4"), png);
        using var expected = await Render(Component(@"\u20013?\u25991?"), png);
        Assert.Contains(actual.Pixels, pixel => pixel.Red < 128);
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>前导空段和正文前空格真正影响字形位置，末尾两个par只额外保留一个空段。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LeadingBlankParagraphAndSpacesReachRaster(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontSize = 18, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1{\fonttbl{\f0 Arial;}}\f0\fs36\par  H  \par\par}" } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default; using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = png ? 24 : 18, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        canvas.DrawShapedText(shaper, " H  ", 0, -paint.FontMetrics.Ascent + paint.FontSpacing, paint);
#pragma warning restore CS0618
        canvas.Flush(); Assert.Contains(actual.Pixels, pixel => pixel.Red < 128);
        for (int y = 0; y < 160; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    private const string MixedRtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}{\f1 Microsoft YaHei;}}{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}\f0\fs72\cf1 H{\f1\cf2 H}\par H{\f1\cf2 H}\par H{\f1\cf2 H}}";

    /// <summary>字体A的Leading与字体B的上升/下降属于同一行框，不能只取某一段总行距。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MixedFontsUseCommonBaselineEnvelope(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontSize = 12, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = MixedRtf } };
        using SKBitmap actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var faceA = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using var faceB = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Normal) ?? SKTypeface.Default;
        using SKShaper shapeA = new(faceA); using SKShaper shapeB = new(faceB);
#pragma warning disable CS0618
        using SKPaint paintA = new() { Typeface = faceA, TextSize = png ? 48 : 36, Color = SKColors.Red, IsAntialias = true, SubpixelText = true };
        using SKPaint paintB = new() { Typeface = faceB, TextSize = paintA.TextSize, Color = SKColors.Blue, IsAntialias = true, SubpixelText = true };
        float ascent = Math.Min(paintA.FontMetrics.Ascent, paintB.FontMetrics.Ascent);
        float height = -ascent + Math.Max(paintA.FontMetrics.Descent, paintB.FontMetrics.Descent) + Math.Max(paintA.FontMetrics.Leading, paintB.FontMetrics.Leading);
        Assert.True(height > Math.Max(paintA.FontSpacing, paintB.FontSpacing) + .01, "字体组合应可区分各段最大行距与共同基线包络。");
        float baseline = -ascent;
        float widthA = shapeA.Shape("H", paintA).Width;
        for (int line = 0; line < 3; line++)
        {
            canvas.DrawShapedText(shapeA, "H", 0, baseline, paintA);
            canvas.DrawShapedText(shapeB, "H", widthA, baseline, paintB); baseline += height;
        }
#pragma warning restore CS0618
        canvas.Flush();
        Assert.Contains(actual.Pixels, pixel => pixel.Red > 128 && pixel.Blue < 128);
        Assert.Contains(actual.Pixels, pixel => pixel.Blue > 128 && pixel.Red < 128);
        for (int y = 0; y < 280; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>空白段保留RTF明确的字号，组件默认字号只是继承值，不能强制撑高所有显式小字号段。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task StyledBlankLineUsesItsOwnMetrics(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontSize = 48, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0\fs36 H\par\par H}" } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default; using SKShaper shaper = new(face);
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = png ? 24 : 18, Color = SKColors.Black, IsAntialias = true, SubpixelText = true };
        canvas.DrawShapedText(shaper, "H", 0, -paint.FontMetrics.Ascent, paint);
        canvas.DrawShapedText(shaper, "H", 0, -paint.FontMetrics.Ascent + paint.FontSpacing * 2, paint);
#pragma warning restore CS0618
        canvas.Flush();
        for (int y = 0; y < 280; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>不同字号/粗斜体/颜色共用基线，下划线位置及线宽按同一输出比例缩放。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task StyledRunsKeepSizeColorAndUnderline(bool png)
    {
        const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}\f0\fs24\cf1 H{\fs60\b\i\cf2\ul H}\par H{\fs60\b\i\cf2\ul H}}";
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontSize = 10, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = rtf } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var faceA = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        using var faceB = SKTypeface.FromFamilyName("Arial", SKFontStyle.BoldItalic) ?? SKTypeface.Default;
        using SKShaper shapeA = new(faceA); using SKShaper shapeB = new(faceB); float scale = png ? 96f / 72 : 1;
#pragma warning disable CS0618
        using SKPaint paintA = new() { Typeface = faceA, TextSize = 12 * scale, Color = SKColors.Red, IsAntialias = true, SubpixelText = true };
        using SKPaint paintB = new() { Typeface = faceB, TextSize = 30 * scale, Color = SKColors.Blue, IsAntialias = true, SubpixelText = true };
        float ascent = Math.Min(paintA.FontMetrics.Ascent, paintB.FontMetrics.Ascent);
        float height = -ascent + Math.Max(paintA.FontMetrics.Descent, paintB.FontMetrics.Descent) + Math.Max(paintA.FontMetrics.Leading, paintB.FontMetrics.Leading);
        float widthA = shapeA.Shape("H", paintA).Width, widthB = shapeB.Shape("H", paintB).Width;
        using SKPaint underline = new() { Color = SKColors.Blue, StrokeWidth = Math.Max(.6f * scale, paintB.TextSize / 16), IsAntialias = true };
        for (int line = 0; line < 2; line++)
        {
            float baseline = -ascent + height * line;
            canvas.DrawShapedText(shapeA, "H", 0, baseline, paintA); canvas.DrawShapedText(shapeB, "H", widthA, baseline, paintB);
            float y = baseline + Math.Max(scale, paintB.TextSize / 12); canvas.DrawLine(widthA, y, widthA + widthB, y, underline);
        }
#pragma warning restore CS0618
        canvas.Flush();
        for (int y = 0; y < 280; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>原生RichObject实际导入/布局后消费相同RTF样式；关闭转换时仍按原安全纯文本路径，不强制启用样式。</summary>
    [Theory]
    [InlineData(false, true)] [InlineData(true, true)]
    [InlineData(false, false)] [InlineData(true, false)]
    public async Task NativeRichObjectReachesRendererAndHonorsConversion(bool png, bool convert)
    {
        XElement rich = new("RichObject", new XAttribute("Width", "340.2"), new XAttribute("Height", "340.2"),
            new XAttribute("Border.Lines", "None"), new XAttribute("Font", "Arial, 12pt"),
            new XAttribute("ConvertRichText", convert), new XAttribute("Text", MixedRtf));
        XElement page = new("ReportPage",
            new XAttribute("PaperWidth", 100), new XAttribute("PaperHeight", 100),
            new XAttribute("LeftMargin", 0), new XAttribute("TopMargin", 0), new XAttribute("RightMargin", 0), new XAttribute("BottomMargin", 0),
            new XElement("ReportTitleBand", new XAttribute("Height", "340.2"), rich));
        XDocument source = new(new XElement("Report", page));
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source.ToString()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        var content = Assert.IsType<RichTextLayoutContent>(component.Content); Assert.True(content.IsRtf); Assert.Equal(convert, content.ConvertRichText);
        using var actual = await Render(component, png);
        if (!convert)
        {
            Assert.DoesNotContain(actual.Pixels, pixel => pixel.Red > 128 && pixel.Blue < 128);
            Assert.DoesNotContain(actual.Pixels, pixel => pixel.Blue > 128 && pixel.Red < 128);
            Assert.Contains(actual.Pixels, pixel => pixel.Red < 128 && pixel.Blue < 128); return;
        }
        using var expected = await Render(new() { Bounds = new(0, 0, 90, 90), FontSize = 12, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = MixedRtf } }, png);
        for (int y = 0; y < 280; y++) for (int x = 0; x < 160; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
        Assert.Equal(MixedRtf, Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]).Content);
    }

    private static async Task<SKBitmap> Render(LayoutComponent component, bool png)
    {
        if (png)
            return SKBitmap.Decode((await new PngReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 100, Height = 100, Bands = [new() { Components = [component] }] }] } })).Content);
        SKBitmap bitmap = new(400, 400); using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White);
        SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty); canvas.Flush(); return bitmap;
    }

    /// <summary>长Run必须按真实可用宽度换行；实际墨迹应等价于相同位置的显式RTF换行。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task AutomaticWrapMatchesExplicitStyledLines(bool png, bool mixed)
    {
        const string prefix = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}\f0\fs36 ";
        string source = prefix + (mixed ? @"{\cf1 HH}{\cf2 HH}" : "HHHH") + "}";
        string manual = prefix + (mixed ? @"{\cf1 HH}{\cf2 H}\par{\cf2 H}" : @"H\par H\par H\par H") + "}";
        LayoutComponent Component(string rtf) => new() { Bounds = new(0, 0, mixed ? 14 : 8, 90), FontSize = 12, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = rtf } };
        var component = Component(source);
        using var actual = await Render(component, png); using var expected = await Render(Component(manual), png);
        for (int y = 0; y < 280; y++) for (int x = 0; x < 100; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
        Assert.Equal(source, Assert.IsType<RichTextLayoutContent>(component.Content).Content);
    }

    /// <summary>相同H字形不同字号时按对应范围的样式度量，并保留续行颜色和下划线。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task WrappedLargeFontRunKeepsContinuationStyle(bool png)
    {
        const string prefix = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}\f0\fs24 ";
        string automatic = prefix + @"{\cf1 H}{\cf2\fs48\ul HH}}";
        string manual = prefix + @"{\cf1 H}{\cf2\fs48\ul H}\par{\cf2\fs48\ul H}}";
        LayoutComponent Component(string rtf) => new() { Bounds = new(0, 0, 14, 90), FontSize = 12, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = rtf } };
        using var actual = await Render(Component(automatic), png); using var expected = await Render(Component(manual), png);
        for (int y = 0; y < 280; y++) for (int x = 0; x < 100; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    /// <summary>分页快照必须覆盖完整RTF原文，保留布局指定的毫米行距，而不是重新输出黑色HHHH。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MeasuredSnapshotDrawsOnlySelectedLinesAtLayoutAdvances(bool png)
    {
        LayoutComponent component = new() { Bounds = new(0, 0, 90, 90), FontFamily = "Arial", FontSize = 18, BorderLines = ReportBorderLines.None,
            Content = new RichTextLayoutContent { IsRtf = true, Content = @"{\rtf1\ansi HHHH}", MeasuredLines =
            [new() { Height = 8, Runs = [new() { Text = "A", FontFamily = "Arial", FontSize = 18, Foreground = "#ff0000" }] },
             new() { Height = 8, Runs = [new() { Text = "B", FontFamily = "Arial", FontSize = 18, Foreground = "#0000ff" }] }] } };
        using var actual = await Render(component, png);
        using SKBitmap expected = new(actual.Width, actual.Height); using SKCanvas canvas = new(expected); canvas.Clear(SKColors.White);
        using var face = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default; using SKShaper shape = new(face);
        float scale = png ? 96f / 72 : 1;
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = 18 * scale, Color = SKColors.Red, IsAntialias = true, SubpixelText = true };
        canvas.DrawShapedText(shape, "A", 0, -paint.FontMetrics.Ascent, paint); paint.Color = SKColors.Blue;
        canvas.DrawShapedText(shape, "B", 0, (float)(8 * 72 / 25.4 * scale) - paint.FontMetrics.Ascent, paint);
#pragma warning restore CS0618
        canvas.Flush();
        for (int y = 0; y < 100; y++) for (int x = 0; x < 100; x++) Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }
}

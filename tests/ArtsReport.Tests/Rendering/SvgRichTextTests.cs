using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using Xunit.Abstractions;

namespace ArtsReport.Tests.Rendering;

/// <summary>SVG富文本轮廓、资源引用与实际几何对照；不是独立浏览器/Office客户端视觉验收。</summary>
public sealed class SvgRichTextTests(ITestOutputHelper output)
{
    private static readonly XNamespace S = "http://www.w3.org/2000/svg";
    private const string Prefix = @"{\rtf1{\fonttbl\f0 Arial;}{\colortbl;\red255\green255\blue0;}\f0\fs36 ";

    /// <summary>输出由path/rect组成，不依赖字体重排或位图，多个对象/页面的本地资源引用均独立有效。</summary>
    [Fact]
    public async Task NativeMarkupIsVectorAndResourcesAreIsolated()
    {
        ReportLayoutDocument layout = new();
        for (int page = 0; page < 2; page++) layout.Pages.Add(new() { Width = 100, Height = 100, Bands = [new() { Components =
            [Component(@"\highlight1 H\ul H", new(0, 0, 20, 4)), Component("H", new(30, 0, 20, 4))] }] });
        var document = await Export(layout); var fragments = document.Descendants(S + "svg").Where(element => (string?)element.Attribute("class") == "rtf-vector").ToArray();
        Assert.Equal(4, fragments.Length); Assert.All(fragments, fragment => Assert.Equal("hidden", (string?)fragment.Attribute("overflow")));
        Assert.NotEmpty(document.Descendants(S + "path")); Assert.Empty(document.Descendants(S + "image")); Assert.Empty(document.Descendants(S + "text"));
        string[] ids = document.Descendants().Attributes("id").Select(attribute => attribute.Value).ToArray();
        Assert.NotEmpty(ids); Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        foreach (var attribute in document.Descendants().Attributes())
            foreach (Match match in Regex.Matches(attribute.Value, @"url\(#([^)]+)\)")) Assert.Contains(match.Groups[1].Value, ids);
        foreach (var fragment in fragments)
        {
            var ownIds = fragment.DescendantsAndSelf().Attributes("id").Select(attribute => attribute.Value).ToArray();
            foreach (var attribute in fragment.DescendantsAndSelf().Attributes())
                foreach (Match match in Regex.Matches(attribute.Value, @"url\(#([^)]+)\)")) Assert.Contains(match.Groups[1].Value, ownIds);
        }
        output.WriteLine(string.Join("\n", fragments[0].DescendantsAndSelf().Select(element => element.Name.LocalName + " " + string.Join(" ", element.Attributes().Where(attribute => attribute.Name.LocalName != "d")))));
    }

    /// <summary>复用既有折行与样式，不泄漏原始RTF为绘图脚本；标题只提供实际选中内容的可访问说明。</summary>
    [Fact]
    public async Task PreparedRowsOverrideOriginalContentAndUseFixedAdvances()
    {
        var component = Component("WRONG", new(0, 0, 40, 20));
        var content = (RichTextLayoutContent)component.Content!;
        content.MeasuredLines = [new() { Height = 8, Runs = [new() { Text = "A", FontFamily = "Arial", FontSize = 12, Background = "#FFFF00" }] },
            new() { Height = 8, Runs = [new() { Text = "B", FontFamily = "Arial", FontSize = 12, Foreground = "#0000FF" }] }];
        var document = await Export(Layout(component));
        Assert.Equal("A\nB", Assert.Single(document.Descendants(S + "title")).Value);
        Assert.DoesNotContain("WRONG", document.ToString()); Assert.Equal("WRONG}", content.Content[^6..]);
        Assert.True(document.Descendants(S + "path").Count() >= 2);
        var paths = document.Descendants(S + "path").ToArray();
        Assert.Equal(2, paths.Length);
        var first = Translation(paths[0]); var second = Translation(paths[1]);
        Assert.InRange(Math.Abs(second.Y - first.Y - 8 * 96 / 25.4), 0, .001);
    }

    /// <summary>实际SVG轮廓与独立HarfBuzz结果对照，覆盖连字/字偶距和非拉丁组合，不按字符序号猜测glyph位置。</summary>
    [Theory]
    [InlineData("office AV ffi")]
    [InlineData("a\u0301 V")]
    [InlineData("\u0633\u0644\u0627\u0645")]
    public async Task OutlinesFollowShapedGlyphs(string text)
    {
        // 测试快照直传Unicode，避免测试夹具本身再次经过RTF代码页解码。
        var component = Component("unused", new(0, 0, 100, 30));
        ((RichTextLayoutContent)component.Content!).MeasuredLines = [new() { Height = 8, Runs = [new() { Text = text, FontFamily = "Arial", FontSize = 18 }] }];
        var document = await Export(Layout(component));
        using var typeface = SKTypeface.FromFamilyName("Arial");
        // 与Common当前Skia 2.88绘制入口使用相同互操作API；仅本机参考绘制区间兼容旧成员。
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = typeface, TextSize = 24, IsAntialias = true, SubpixelText = true };
        using SKShaper shaper = new(typeface); using SKFont font = new(typeface, 24);
        var shape = shaper.Shape(text, paint); var actual = document.Descendants(S + "path").ToArray();
        int visibleIndex = 0;
        for (int index = 0; index < shape.Codepoints.Length; index++)
        {
            using var expected = font.GetGlyphPath(checked((ushort)shape.Codepoints[index]));
            if (expected is null || expected.IsEmpty) continue;
            Assert.True(visibleIndex < actual.Length);
            using var path = SKPath.ParseSvgPathData((string)actual[visibleIndex].Attribute("d")!);
            AssertRectNear(expected.Bounds, path.Bounds);
            var point = Translation(actual[visibleIndex++]);
            Assert.InRange(Math.Abs(point.X - shape.Points[index].X), 0, .001);
            Assert.InRange(Math.Abs(point.Y - (shape.Points[index].Y - paint.FontMetrics.Ascent)), 0, .001);
        }
        Assert.Equal(visibleIndex, actual.Length);
#pragma warning restore CS0618
    }

    /// <summary>输出底色的尺寸由真实整形前进宽度和字体包络决定；尾部空格也占色块，但透明段不补整块背景。</summary>
    [Fact]
    public async Task CharacterBackgroundUsesAdvanceAndFontEnvelope()
    {
        var document = await Export(Layout(Component(@"\highlight1 H \highlight0 H", new(0, 0, 40, 20))));
        var background = Assert.Single(document.Descendants(S + "rect").Where(rect => (string?)rect.Attribute("fill") == "yellow"));
        using var typeface = SKTypeface.FromFamilyName("Arial");
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = typeface, TextSize = 24, IsAntialias = true, SubpixelText = true };
        using SKShaper shaper = new(typeface);
        Assert.InRange(Math.Abs(Number(background, "width") - shaper.Shape("H ", paint).Width), 0, .001);
        var metrics = paint.FontMetrics;
        Assert.InRange(Math.Abs(Number(background, "height") - (-metrics.Ascent + metrics.Descent + Math.Max(0, metrics.Leading))), 0, .001);
#pragma warning restore CS0618
    }

    private static void AssertRectNear(SKRect expected, SKRect actual)
    {
        Assert.InRange(Math.Abs(expected.Left - actual.Left), 0, .002);
        Assert.InRange(Math.Abs(expected.Top - actual.Top), 0, .002);
        Assert.InRange(Math.Abs(expected.Right - actual.Right), 0, .002);
        Assert.InRange(Math.Abs(expected.Bottom - actual.Bottom), 0, .002);
    }

    private static SKPoint Translation(XElement element)
    {
        string transform = (string?)element.Attribute("transform") ?? "translate(0 0)";
        Assert.StartsWith("translate(", transform);
        var parts = transform[10..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new(float.Parse(parts[0], CultureInfo.InvariantCulture), parts.Length > 1 ? float.Parse(parts[1], CultureInfo.InvariantCulture) : 0);
    }

    private static double Number(XElement element, string attribute) => double.Parse((string)element.Attribute(attribute)!, CultureInfo.InvariantCulture);

    /// <summary>零尺寸仅跳过内容，非法无限几何明确报错；取消请求不能生成成功输出。</summary>
    [Fact]
    public async Task GeometryAndCancellationHaveExplicitBoundaries()
    {
        var document = await Export(Layout(Component("H", new(0, 0, 0, 4)))); Assert.Empty(document.Descendants(S + "path"));
        await Assert.ThrowsAsync<ArtsReport.Rendering.ReportRenderingException>(() => new SvgReportExporter().RenderAsync(new() { LayoutDocument = Layout(Component("H", new(0, 0, double.PositiveInfinity, 4))) }));
        using CancellationTokenSource cancelled = new(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SvgReportExporter().RenderAsync(new() { LayoutDocument = Layout(Component("H", new(0, 0, 10, 4))) }, cancelled.Token));
    }

    private static LayoutComponent Component(string body, LayoutRectangle bounds) => new() { Bounds = bounds, FontSize = 18, BorderLines = ReportBorderLines.None,
        Content = new RichTextLayoutContent { IsRtf = true, Content = Prefix + body + "}" } };
    private static ReportLayoutDocument Layout(LayoutComponent component) => new() { Pages = [new() { Width = 100, Height = 100, Bands = [new() { Components = [component] }] }] };
    private static async Task<XDocument> Export(ReportLayoutDocument layout) => XDocument.Parse(Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content));
}

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export;

/// <summary>验证真实字体折行、显式空行及PNG/SVG多行输出，不改写原文字。</summary>
public sealed class RasterVectorMultilineTests
{
    /// <summary>垂直对齐以两行整块为单位，不能把每行都放在组件中央而重叠。</summary>
    [Theory]
    [InlineData(TextVerticalAlignment.Top)]
    [InlineData(TextVerticalAlignment.Center)]
    [InlineData(TextVerticalAlignment.Bottom)]
    public async Task TwoLineBlockAlignsAsOneBlock(TextVerticalAlignment vertical)
    {
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 20), FontFamily = "Arial", FontSize = 8, Foreground = "#0000FF",
            Content = new TextLayoutContent { Text = "M\nM", WordWrap = false, VerticalAlignment = vertical } };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 40, Height = 40, Bands = [new() { Components = [component] }] }] };
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        List<int> inkRows = [];
        for (int y = Pixel(10); y < Pixel(30); y++)
            if (Enumerable.Range(Pixel(10), Pixel(30) - Pixel(10)).Any(x => { SKColor pixel = bitmap.GetPixel(x, y); return pixel.Blue > 180 && pixel.Red < 100 && pixel.Green < 100; })) inkRows.Add(y);
        Assert.NotEmpty(inkRows);
        Assert.Equal(2, inkRows.Where((row, index) => index == 0 || row > inkRows[index - 1] + 1).Count());
        double center = (Pixel(10) + Pixel(30)) / 2d, average = inkRows.Average();
        if (vertical == TextVerticalAlignment.Top) Assert.True(average < center - 10);
        else if (vertical == TextVerticalAlignment.Bottom) Assert.True(average > center + 10);
        else Assert.InRange(average, center - 4, center + 4);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XElement[] lines = XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "tspan").ToArray();
        Assert.Equal(2, lines.Length);
        Assert.True(double.Parse((string)lines[1].Attribute("y")!, CultureInfo.InvariantCulture) > double.Parse((string)lines[0].Attribute("y")!, CultureInfo.InvariantCulture) + 9);
    }

    /// <summary>多个对象及多个页面的裁剪标识独立且全部引用有效，不覆盖其他对象的区域。</summary>
    [Fact]
    public async Task SvgClipIdsRemainUniqueAcrossObjectsAndPages()
    {
        ReportLayoutDocument layout = new();
        for (int page = 0; page < 2; page++) layout.Pages.Add(new() { Width = 50, Height = 40, Bands = [new() { Components =
            [new() { Bounds = new(5, 5, 10, 10), Content = new TextLayoutContent { Text = "A" } },
             new() { Bounds = new(20, 5, 15, 10), Content = new TextLayoutContent { Text = "B" } }] }] });
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XDocument document = XDocument.Parse(Encoding.UTF8.GetString(svg.Content));
        string[] ids = document.Descendants(s + "clipPath").Select(clip => (string)clip.Attribute("id")!).ToArray();
        Assert.Equal(4, ids.Length);
        Assert.Equal(4, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ids.Select(id => $"url(#{id})"), document.Descendants(s + "text").Select(text => (string?)text.Attribute("clip-path")));
    }

    /// <summary>emoji连接序列和组合字符必须整体折行，测量调用方保有真实塑形宽度职责。</summary>
    [Fact]
    public void MeasuredWrappingKeepsWholeTextElements()
    {
        string[] expected = ["👩‍💻", "e\u0301", "中"];
        Assert.Equal(expected, MeasuredTextLineBreaker.WrapLine(string.Concat(expected), 1, text => new StringInfo(text).LengthInTextElements));
        Assert.Equal(new[] { "A", "", "B", "" }, MeasuredTextLineBreaker.BreakLines("A\r\n\rB\n", 20, text => text.Length, false));
        Assert.Equal(new[] { "" }, MeasuredTextLineBreaker.BreakLines("", 20, text => text.Length, true));
    }

    /// <summary>SVG输出每行独立tspan与本对象裁剪区域，PNG实际字符行数一致，关闭折行仍尊重显式换行。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task MultilineOutputsKeepLinesAndClip(bool wrap, bool explicitLines)
    {
        string original = explicitLines ? "M\rM\r\nM\n" : "MMMM";
        TextLayoutContent content = new() { Text = original, WordWrap = wrap };
        LayoutComponent component = new() { Bounds = new(10, 10, 6, 20), FontFamily = "Arial", FontSize = 8, Foreground = "#0000FF", Content = content };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 40, Height = 40, Bands = [new() { Components = [component] }] }] };
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XDocument document = XDocument.Parse(Encoding.UTF8.GetString(svg.Content));
        XElement text = Assert.Single(document.Descendants(s + "text"));
        XElement[] lines = text.Elements(s + "tspan").ToArray();
        if (explicitLines) Assert.Equal(new[] { "M", "M", "M", "" }, lines.Select(line => line.Value));
        else
        {
            Assert.Equal("MMMM", string.Concat(lines.Select(line => line.Value)));
            if (wrap) Assert.True(lines.Length > 1); else Assert.Single(lines);
        }
        Assert.NotNull(text.Attribute("clip-path"));
        XElement clip = Assert.Single(document.Descendants(s + "clipPath"));
        Assert.Equal($"url(#{clip.Attribute("id")!.Value})", (string?)text.Attribute("clip-path"));
        Assert.Equal("userSpaceOnUse", (string?)clip.Attribute("clipPathUnits"));
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        int rowGroups = 0;
        bool previous = false;
        for (int y = Pixel(10); y < Pixel(30); y++)
        {
            bool ink = Enumerable.Range(Pixel(10), Pixel(16) - Pixel(10)).Any(x => { SKColor pixel = bitmap.GetPixel(x, y); return pixel.Blue > 180 && pixel.Red < 100 && pixel.Green < 100; });
            if (ink && !previous) rowGroups++;
            previous = ink;
            Assert.Equal(SKColors.White, bitmap.GetPixel(Pixel(16) + 1, y));
        }
        Assert.Equal(lines.Count(line => line.Value.Length > 0), rowGroups);
        Assert.Equal(original, content.Text);
    }
    private static int Pixel(double millimeters) => (int)Math.Ceiling(millimeters / 25.4 * 96);
}

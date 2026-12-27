using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export;

/// <summary>验证PNG/SVG水平截断按实际整串度量，并共享完整字符/词边界。</summary>
public sealed class RasterVectorTrimmingTests
{
    /// <summary>伪度量按文本元素计宽，严格验证emoji/组合字完整性、词边界及极窄宽度。</summary>
    [Theory]
    [InlineData("👩‍💻é中文", 2, TextTrimming.Character, "👩‍💻é")]
    [InlineData("👩‍💻é中文", 2, TextTrimming.EllipsisCharacter, "👩‍💻…")]
    [InlineData("one two three", 8, TextTrimming.Word, "one two")]
    [InlineData("one two three", 8, TextTrimming.EllipsisWord, "one two…")]
    [InlineData("longword", 4, TextTrimming.EllipsisWord, "…")]
    [InlineData("abc", 0.5, TextTrimming.EllipsisCharacter, "")]
    [InlineData("abc", 0, TextTrimming.Character, "")]
    [InlineData("abc", 0, TextTrimming.None, "abc")]
    [InlineData("abc", 3, TextTrimming.EllipsisCharacter, "abc")]
    public void SharedTrimmingPreservesBoundaries(string text, double width, TextTrimming mode, string expected)
    {
        Assert.Equal(expected, MeasuredTextLineBreaker.TrimLine(text, width, mode, value => StringInfo.ParseCombiningCharacters(value).Length));
    }

    /// <summary>五种模式保留关闭语义、完整字符/词边界和省略号，并用独立PNG渲染比较证明实际绘制文字正确。</summary>
    [Theory]
    [InlineData(TextTrimming.None)]
    [InlineData(TextTrimming.Character)]
    [InlineData(TextTrimming.Word)]
    [InlineData(TextTrimming.EllipsisCharacter)]
    [InlineData(TextTrimming.EllipsisWord)]
    public async Task TrimmingModesReachSvgAndRealPng(TextTrimming trimming)
    {
        const string original = "one two three four five";
        TextLayoutContent text = new() { Text = original, WordWrap = false, Trimming = trimming };
        // 整英寸几何恰好96像素，排除PNG累计坐标取整与SVG分数几何的边界差异。
        LayoutComponent component = new() { Bounds = new(25.4, 10, 25.4, 12), FontFamily = "Arial", FontSize = 12, Foreground = "#0000FF", Content = text };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 80, Height = 50, Bands = [new() { Components = [component] }] }] };
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        string displayed = Assert.Single(XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "tspan")).Value;
        if (trimming == TextTrimming.None) Assert.Equal(original, displayed);
        else
        {
            Assert.NotEqual(original, displayed);
            bool ellipsis = trimming is TextTrimming.EllipsisCharacter or TextTrimming.EllipsisWord;
            Assert.Equal(ellipsis, displayed.EndsWith('…'));
            string prefix = displayed.TrimEnd('…');
            Assert.StartsWith(prefix, original, StringComparison.Ordinal);
            if (trimming is TextTrimming.Word or TextTrimming.EllipsisWord)
                Assert.True(prefix.Length == 0 || prefix.Length == original.Length || char.IsWhiteSpace(original[prefix.Length]));
            using SKTypeface face = SKTypeface.FromFamilyName("Arial");
            using SKFont font = new(face, 16);
            Assert.True(font.MeasureText(displayed) <= 92);
        }
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(original, text.Text);
        // 使用已确定的文字、关闭Trimming再画一次，实际PNG须完全一致，不只检查导出成功。
        text.Text = displayed;
        text.Trimming = TextTrimming.None;
        var reference = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(reference.Content, png.Content);
    }
}

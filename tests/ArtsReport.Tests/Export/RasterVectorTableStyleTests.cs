using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export;

/// <summary>验证PNG真实文字像素与SVG属性消费表格单元格字体、底色和两轴对齐。</summary>
public sealed class RasterVectorTableStyleTests
{
    /// <summary>共享解析器保持继承/覆盖和新快照语义，null格底不复制组件底色而重复叠加。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedResolverPreservesNullableOverrides(bool overrides)
    {
        LayoutComponent component = new() { FontFamily = "Arial", FontSize = 12, Foreground = "#0000FF", Background = "#CCCCCC",
            Bold = true, Italic = true, BorderLines = ReportBorderLines.Left, BorderColor = "#FF0000", BorderWidth = 2 };
        TableLayoutCell cell = new() { HorizontalAlignment = TextHorizontalAlignment.Right, VerticalAlignment = TextVerticalAlignment.Bottom };
        if (overrides)
        {
            cell.FontFamily = "Calibri"; cell.FontSize = 8; cell.Foreground = "#008000"; cell.Background = "#FFFF00";
            cell.Bold = false; cell.Italic = false; cell.BorderLines = ReportBorderLines.None; cell.BorderColor = "#0000FF"; cell.BorderWidth = 4;
        }
        LayoutComponent style = TableCellStyleResolver.Resolve(component, cell);
        Assert.NotSame(component, style);
        Assert.Equal(overrides ? "Calibri" : "Arial", style.FontFamily);
        Assert.Equal(overrides ? 8 : 12, style.FontSize);
        Assert.Equal(overrides ? "#008000" : "#0000FF", style.Foreground);
        Assert.Equal(overrides ? "#FFFF00" : null, style.Background);
        Assert.Equal(!overrides, style.Bold);
        Assert.Equal(!overrides, style.Italic);
        Assert.Equal(overrides ? ReportBorderLines.None : ReportBorderLines.All, style.BorderLines);
        Assert.Equal(overrides ? "#0000FF" : "#FF0000", style.BorderColor);
        Assert.Equal(overrides ? 4 : 2, style.BorderWidth);
        TextLayoutContent text = Assert.IsType<TextLayoutContent>(style.Content);
        Assert.True(text.WordWrap);
        Assert.Equal(cell.HorizontalAlignment, text.HorizontalAlignment);
        Assert.Equal(cell.VerticalAlignment, text.VerticalAlignment);
        Assert.True(component.Bold);
        Assert.Equal("#CCCCCC", component.Background);
    }

    /// <summary>九种对齐组合保留黄色格底和蓝色字符，显式false字体覆盖不能继承组件粗斜体。</summary>
    [Theory]
    [InlineData(TextHorizontalAlignment.Left, TextVerticalAlignment.Top)]
    [InlineData(TextHorizontalAlignment.Left, TextVerticalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Left, TextVerticalAlignment.Bottom)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Top)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Center, TextVerticalAlignment.Bottom)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Top)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Right, TextVerticalAlignment.Bottom)]
    public async Task CellOverridesReachPixelsAndNativeSvg(TextHorizontalAlignment horizontal, TextVerticalAlignment vertical)
    {
        TableLayoutCell cell = new() { Text = "M", FontFamily = "Arial", FontSize = 8, Foreground = "#0000FF", Background = "#FFFF00",
            Bold = false, Italic = false, BorderLines = ReportBorderLines.None, HorizontalAlignment = horizontal, VerticalAlignment = vertical };
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 12), FontFamily = "Calibri", FontSize = 14, Foreground = "#008000",
            Background = "#CCCCCC", Bold = true, Italic = true, Content = new TableLayoutContent { Rows = [new() { Height = 12, Cells = [cell] }] } };
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 50, Height = 40, Bands = [new() { Components = [component] }] }] };
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        int left = Pixel(10), right = Pixel(30), top = Pixel(10), bottom = top + Pixel(12);
        Assert.Equal(SKColors.Yellow, bitmap.GetPixel(left + 2, top + 2));
        List<(int X, int Y)> ink = [];
        for (int y = top; y < bottom; y++) for (int x = left; x < right; x++)
        {
            SKColor color = bitmap.GetPixel(x, y);
            if (color.Blue > 180 && color.Red < 100 && color.Green < 100) ink.Add((x, y));
        }
        Assert.NotEmpty(ink);
        double centerX = (left + right) / 2d, centerY = (top + bottom) / 2d;
        if (horizontal == TextHorizontalAlignment.Left) Assert.True(ink.Max(pixel => pixel.X) < centerX - 10);
        else if (horizontal == TextHorizontalAlignment.Right) Assert.True(ink.Min(pixel => pixel.X) > centerX + 10);
        else Assert.InRange((ink.Min(pixel => pixel.X) + ink.Max(pixel => pixel.X)) / 2d, centerX - 3, centerX + 3);
        if (vertical == TextVerticalAlignment.Top) Assert.True(ink.Max(pixel => pixel.Y) < centerY - 8);
        else if (vertical == TextVerticalAlignment.Bottom) Assert.True(ink.Min(pixel => pixel.Y) > centerY + 8);
        else Assert.InRange((ink.Min(pixel => pixel.Y) + ink.Max(pixel => pixel.Y)) / 2d, centerY - 3, centerY + 3);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XDocument vector = XDocument.Parse(Encoding.UTF8.GetString(svg.Content));
        XElement text = Assert.Single(vector.Descendants(s + "text"));
        Assert.Equal("M", text.Value);
        Assert.Equal("#0000FF", (string?)text.Attribute("fill"));
        Assert.Equal("Arial", (string?)text.Attribute("font-family"));
        Assert.Equal("10.667", (string?)text.Attribute("font-size"));
        Assert.Equal("normal", (string?)text.Attribute("font-weight"));
        Assert.Equal("normal", (string?)text.Attribute("font-style"));
        Assert.Equal(horizontal switch { TextHorizontalAlignment.Center => "middle", TextHorizontalAlignment.Right => "end", _ => "start" }, (string?)text.Attribute("text-anchor"));
        Assert.Equal(vertical switch { TextVerticalAlignment.Center => "central", TextVerticalAlignment.Bottom => "text-after-edge", _ => "hanging" }, (string?)text.Attribute("dominant-baseline"));
        XElement fill = Assert.Single(vector.Descendants(s + "rect"), rect => (string?)rect.Attribute("class") == "table-cell-background");
        Assert.Equal("#FFFF00", (string?)fill.Attribute("fill"));
        Assert.True(component.Bold);
        Assert.False(cell.Bold);
    }

    private static int Pixel(double millimeters) => (int)Math.Ceiling(millimeters / 25.4 * 96);
}

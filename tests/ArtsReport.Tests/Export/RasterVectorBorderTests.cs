using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export;

/// <summary>验证PNG真实像素和SVG可编辑线段保留普通组件及表格的选择性边框。</summary>
public sealed class RasterVectorBorderTests
{
    /// <summary>横纵合并只画完整外沿，未覆盖的颜色线宽继承组件，不在合并内部产生接缝。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergedCellBordersInheritWithoutInternalSeams(bool vertical)
    {
        TableLayoutCell cell = new() { ColumnSpan = vertical ? 1 : 2, RowSpan = vertical ? 2 : 1 };
        TableLayoutContent table = new() { ColumnWidths = vertical ? [20] : [10, 10],
            Rows = vertical ? [new() { Height = 4, Cells = [cell] }, new() { Height = 4 }] : [new() { Height = 8, Cells = [cell] }] };
        var layout = CreateLayout(new() { Bounds = new(10, 10, 20, 8), BorderColor = "#0000FF", BorderWidth = 4, Content = table });
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        Assert.Equal(SKColors.White, bitmap.GetPixel(Pixel(20), Pixel(14)));
        SKColor edge = bitmap.GetPixel(Pixel(20), Pixel(10));
        Assert.True(edge.Blue > 200 && edge.Red < 50 && edge.Green < 50);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XElement[] strokes = XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "line").ToArray();
        Assert.Equal(4, strokes.Length);
        Assert.All(strokes, stroke => { Assert.Equal("#0000FF", (string?)stroke.Attribute("stroke")); Assert.Equal("4", (string?)stroke.Attribute("stroke-width")); });
    }

    /// <summary>四边的16种组合在两类对象中都不能被默认灰框或组件外框覆盖。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    public async Task AllBorderCombinationsReachRasterAndVector(int flags)
    {
        foreach (bool table in new[] { false, true })
        {
            ReportBorderLines lines = (ReportBorderLines)flags;
            LayoutComponent component = new() { Bounds = new(10, 10, 20, 8), BorderLines = table ? ReportBorderLines.All : lines,
                BorderColor = table ? "#0000FF" : "#FF0000", BorderWidth = 4, Content = table
                    ? new TableLayoutContent { Rows = [new() { Height = 8, Cells = [new() { BorderLines = lines, BorderColor = "#FF0000", BorderWidth = 4 }] }] }
                    : new TextLayoutContent() };
            ReportLayoutDocument layout = CreateLayout(component);
            var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
            using SKBitmap bitmap = SKBitmap.Decode(png.Content);
            foreach (var edge in new[] { (ReportBorderLines.Left, 10d, 14d), (ReportBorderLines.Top, 20d, 10d),
                (ReportBorderLines.Right, 30d, 14d), (ReportBorderLines.Bottom, 20d, 18d) })
            {
                SKColor pixel = bitmap.GetPixel(Pixel(edge.Item2), Pixel(edge.Item3));
                if (lines.HasFlag(edge.Item1)) Assert.True(IsRed(pixel), $"{(table ? "表格" : "文本")} {edge.Item1}应为红框，实际{pixel}。");
                else Assert.Equal(SKColors.White, pixel);
            }
            var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
            XNamespace s = "http://www.w3.org/2000/svg";
            XElement[] strokes = XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "line")
                .Where(line => (string?)line.Attribute("class") == (table ? "table-cell-border" : "component-border")).ToArray();
            Assert.Equal(new[] { ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom }.Count(line => lines.HasFlag(line)), strokes.Length);
            Assert.All(strokes, stroke => { Assert.Equal("#FF0000", (string?)stroke.Attribute("stroke")); Assert.Equal("4", (string?)stroke.Attribute("stroke-width")); });
        }
    }

    /// <summary>分格字红框不跟随蓝字，空格仍有框，合法小数线宽及非法回退在SVG/PNG均有效。</summary>
    [Theory]
    [InlineData(4, "4")]
    [InlineData(.5, "0.5")]
    [InlineData(0, "1")]
    [InlineData(-1, "1")]
    [InlineData(double.NaN, "1")]
    [InlineData(double.PositiveInfinity, "1")]
    public async Task CellularBordersUseComponentColorAndPixelWidth(double width, string expected)
    {
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 8), BorderColor = "#FF0000", BorderWidth = width,
            Foreground = "#0000FF", Content = new TextLayoutContent { IsCellular = true, Text = "A",
                Cells = [new() { Bounds = new(0, 0, 8, 8), Text = "A" }, new() { Bounds = new(10, 0, 8, 8) }] } };
        var layout = CreateLayout(component);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XDocument vector = XDocument.Parse(Encoding.UTF8.GetString(svg.Content));
        XElement[] frames = vector.Descendants(s + "rect").Where(frame => (string?)frame.Attribute("class") == "cellular-cell").ToArray();
        Assert.Equal(2, frames.Length);
        Assert.All(frames, frame => { Assert.Equal("#FF0000", (string?)frame.Attribute("stroke")); Assert.Equal(expected, (string?)frame.Attribute("stroke-width")); });
        Assert.Equal("#0000FF", (string?)Assert.Single(vector.Descendants(s + "text")).Attribute("fill"));
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        // 即使细线被抗锯齿，空字符格顶部仍必须是红色而不是白色/蓝色/无效描边。
        SKColor pixel = bitmap.GetPixel(Pixel(24), Pixel(10));
        Assert.True(pixel.Red > pixel.Blue + 20 && pixel.Red > pixel.Green + 20, $"字格应有红框，实际{pixel}。");
    }

    /// <summary>创建足够容纳描边的单页布局，不使用用户数据或外部图像。</summary>
    private static ReportLayoutDocument CreateLayout(LayoutComponent component) => new()
    { Pages = [new() { Width = 50, Height = 40, Bands = [new() { Components = [component] }] }] };

    private static int Pixel(double millimeters) => (int)Math.Ceiling(millimeters / 25.4 * 96);
    private static bool IsRed(SKColor color) => color.Red > 200 && color.Green < 50 && color.Blue < 50;
}

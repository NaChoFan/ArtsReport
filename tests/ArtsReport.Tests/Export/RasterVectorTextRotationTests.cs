using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export;

/// <summary>旋转只影响文字，不移动组件底色、边框或固定裁剪区。</summary>
public sealed class RasterVectorTextRotationTests
{
    /// <summary>固定FRX直接导入或保存重开后，生产布局Angle保留且实际PNG不同于关闭旋转的图像。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FrxRotationReachesRasterAndVector(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-text-box-appearance.frx"));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        LayoutComponent component = Assert.Single(layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).Where(c => c.SourceName == "RotatedFrame"));
        TextLayoutContent content = Assert.IsType<TextLayoutContent>(component.Content);
        Assert.Equal(90, content.Angle);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XElement rotated = Assert.Single(XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "text").Where(t => t.Value == "旋转全框"));
        Assert.StartsWith("rotate(90 ", (string?)rotated.Attribute("transform"));
        Assert.NotNull(rotated.Parent!.Attribute("clip-path"));
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(90, content.Angle);
        content.Angle = 0; // 仅改变测试布局，用同一生产渲染入口建立未旋转参考。
        var reference = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.False(png.Content.SequenceEqual(reference.Content));
    }

    /// <summary>非方形窄条组件内旋转长串，真实PNG墨迹只能留在原矩形，不能使用旋转后的裁剪框。</summary>
    [Theory]
    [InlineData(90)] [InlineData(-90)] [InlineData(45)]
    public async Task RotatedOverflowRemainsInsideUnrotatedRectangle(double angle)
    {
        LayoutComponent component = new() { Bounds = new(25.4, 25.4, 25.4, 7.9375), FontFamily = "Arial", FontSize = 12, Foreground = "#0000FF",
            Content = new TextLayoutContent { Text = "MMMMMMMMMMMM", WordWrap = false, Angle = angle,
                HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center } };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 76.2, Height = 76.2, Bands = [new() { Components = [component] }] }] };
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        int ink = 0;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (pixel.Blue <= 180 || pixel.Red >= 100 || pixel.Green >= 100) continue;
                ink++;
                Assert.InRange(x, 96, 191);
                Assert.InRange(y, 96, 125);
            }
        Assert.True(ink > 30);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XElement rectangle = Assert.Single(XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "clipPath")).Element(s + "rect")!;
        Assert.Equal("96", (string?)rectangle.Attribute("width"));
        Assert.Equal("30", (string?)rectangle.Attribute("height"));
        Assert.Null(rectangle.Attribute("transform"));
    }

    /// <summary>实测旋转后的墨迹方向与组件中心，SVG旋转位于固定裁剪组内且不包裹外观。</summary>
    [Theory]
    [InlineData(0)] [InlineData(90)] [InlineData(-90)] [InlineData(180)] [InlineData(45)]
    public async Task TextRotatesInsideFixedComponentClip(double angle)
    {
        TextLayoutContent content = new() { Text = "MMMM", WordWrap = false, Angle = angle,
            HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center };
        LayoutComponent component = new() { Bounds = new(25.4, 25.4, 25.4, 25.4), FontFamily = "Arial", FontSize = 12,
            Foreground = "#0000FF", Background = "#FFFF00", BorderLines = ReportBorderLines.All, BorderColor = "#FF0000", BorderWidth = 2, Content = content };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 76.2, Height = 76.2, Bands = [new() { Components = [component] }] }] };
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        List<(int X, int Y)> ink = [];
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (pixel.Blue > 180 && pixel.Red < 100 && pixel.Green < 100) ink.Add((x, y));
            }
        Assert.NotEmpty(ink);
        int inkWidth = ink.Max(p => p.X) - ink.Min(p => p.X) + 1;
        int inkHeight = ink.Max(p => p.Y) - ink.Min(p => p.Y) + 1;
        if (Math.Abs(angle) == 90) Assert.True(inkHeight > inkWidth * 3);
        else if (angle is 0 or 180) Assert.True(inkWidth > inkHeight * 3);
        else Assert.InRange(inkWidth / (double)inkHeight, .8, 1.2);
        Assert.InRange(ink.Average(p => p.X), 139, 149);
        Assert.InRange(ink.Average(p => p.Y), 139, 149);
        Assert.Equal(SKColors.Yellow, bitmap.GetPixel(110, 110));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(96, 140));
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XNamespace s = "http://www.w3.org/2000/svg";
        XDocument document = XDocument.Parse(Encoding.UTF8.GetString(svg.Content));
        XElement text = Assert.Single(document.Descendants(s + "text"));
        XElement clip = Assert.Single(document.Descendants(s + "clipPath"));
        if (angle == 0) Assert.Null(text.Attribute("transform"));
        else
        {
            Assert.Equal($"rotate({angle.ToString(CultureInfo.InvariantCulture)} 144 144)", (string?)text.Attribute("transform"));
            Assert.Null(text.Attribute("clip-path"));
            Assert.Equal($"url(#{clip.Attribute("id")!.Value})", (string?)text.Parent!.Attribute("clip-path"));
            Assert.Single(text.Parent.Elements()); // 固定裁剪组仅包含文字，不包含底色或组件框。
        }
        Assert.Equal(4, document.Descendants(s + "line").Count());
        Assert.Equal(angle, content.Angle);
        Assert.Equal("MMMM", content.Text);
    }
}

using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>用自建模板验证带底色、交替填充和外框在读写、实际排版及打印过滤后保持一致。</summary>
public sealed class BandAppearanceTests
{
    /// <summary>构造三条虚拟记录，页面正文仅能容纳一条，检查第二页是否正确使用偶数行背景。</summary>
    /// <returns>原生文件重开、跨页排版及 HTML 预览任务。</returns>
    [Fact]
    public async Task NativeBandSurvivesRoundTripAndKeepsAlternationOnNewPages()
    {
        const string source = """
            <Report>
              <Styles><Style Name="Stripe" Fill.Color="21, 22, 23"/></Styles>
              <ReportPage Name="Main">
                <DataBand Name="Rows" Height="37.8" RowCount="3" Fill.Color="WhiteSmoke" EvenStyle="Stripe"
                          Border.Lines="Left, Bottom" Border.Style="Dot" Border.Color="Gainsboro" Border.Width="2">
                  <TextObject Name="Message" Left="3.78" Top="3.78" Width="40" Height="22" Text="Hello"/>
                </DataBand>
              </ReportPage>
            </Report>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(source));
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var copy = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        var page = Assert.Single(copy.Pages);
        var band = Assert.Single(page.Bands);
        Assert.Equal("#f5f5f5", band.Background);
        Assert.Equal("Stripe", band.EvenStyleName);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, band.BorderLines);
        Assert.Equal(ReportBorderStyle.Dot, band.BorderStyle);
        Assert.Equal(2, band.BorderWidth);
        Assert.Equal("#dcdcdc", band.BorderColor);
        page.Settings.TopMargin = page.Settings.BottomMargin = 5;
        page.Settings.Height = 25;
        var layout = await new ReportLayoutEngine().LayoutAsync(copy, new());
        Assert.Equal(3, layout.Pages.Count);
        var rows = layout.Pages.Select(item => Assert.Single(item.Bands)).ToArray();
        Assert.Equal(new[] { "#f5f5f5", "#151617", "#f5f5f5" }, rows.Select(row => row.Background));
        Assert.Equal("#f5f5f5", band.Background);
        foreach (var row in rows)
        {
            var item = Assert.Single(row.Components);
            Assert.Equal(1, item.Bounds.Left - row.Bounds.Left, 4);
            Assert.Equal(1, item.Bounds.Top - row.Bounds.Top, 4);
            Assert.Equal(2, TableBorderGeometry.CreateForBand(row, 96d / 25.4).Count);
        }
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.DoesNotContain("border-bottom:1px dashed", html);
        Assert.Contains("break-after:page", html);
        Assert.Contains("background-color:#151617;", html);
        Assert.Contains("class=\"band-border-layer\"", html);
        Assert.Contains("stroke-dasharray=\"2 2\"", html);
        Assert.Contains("stroke=\"#dcdcdc\"", html);
    }

    /// <summary>报表带的填充和边线不依附于首个可见组件。隐藏所有不可打印内容后，纸面仍应有真实颜色。</summary>
    /// <returns>打印用途的 HTML、位图及矢量绘制任务。</returns>
    [Fact]
    public async Task PrintedBandRetainsInkWhenAllComponentsAreScreenOnly()
    {
        LayoutBand band = new()
        {
            Bounds = new(5, 5, 30, 10), Background = "#112233", BorderLines = ReportBorderLines.All,
            BorderColor = "#00FF00", BorderWidth = 4,
            Components = [new() { Bounds = new(5, 5, 30, 10), Printable = false, Content = new TextLayoutContent { Text = "ScreenOnly" } }],
        };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 40, Height = 20, Bands = [band] }] };
        RenderContext context = new() { LayoutDocument = layout, Purpose = RenderPurpose.Print };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.DoesNotContain("ScreenOnly", html);
        Assert.Contains("background-color:#112233;", html);
        Assert.Contains("stroke=\"#00FF00\"", html);
        using SKBitmap bitmap = SKBitmap.Decode((await new PngReportExporter().RenderAsync(context)).Content);
        Assert.Equal(new SKColor(17, 34, 51), bitmap.GetPixel(50, 35));
        Assert.Equal(new SKColor(0, 255, 0), bitmap.GetPixel(50, 19));
        Assert.Equal(SKColors.White, bitmap.GetPixel(50, 6));
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content);
        Assert.Contains("class=\"band-fill\"", svg);
        Assert.Contains("class=\"band-border\"", svg);
        Assert.Single(band.Components);
    }
}

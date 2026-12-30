using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility;

/// <summary>使用合成图元核验受限 SVG 的导入、编辑、输出像素和外部资源边界。</summary>
public sealed class FrxEmbeddedSvgTests
{
    /// <summary>保留矩阵变换及路径，移除 DTD，不把灰度和旋转提前烘焙进位图。</summary>
    /// <returns>完成首次解析、编辑、重新打开、布局与输出检查的任务。</returns>
    [Fact]
    public async Task StaticPathsSurviveEditingAndRenderToPreviewAndPrint()
    {
        using var input = Template("""
            <!DOCTYPE svg SYSTEM "https://example.invalid/never.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0, 0, 100, 100" width="100%" height="100%">
              <g transform="matrix(1, 0, 0, 1, 50, 0)" style="fill:#FF0000;">
                <path d="M0 0 L50 0 L50 100 L0 100 z" />
              </g>
            </svg>
            """);
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await serializer.ReadAsync(input, options);
        var picture = Assert.IsType<PictureObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        Assert.StartsWith("data:image/svg+xml;charset=utf-8;base64,", picture.Source, StringComparison.Ordinal);
        Assert.Equal(PictureSourceKind.Base64, picture.SourceKind);
        Assert.Equal(PictureSizeMode.Contain, picture.SizeMode);
        string png = PictureImageProcessor.ApplyTransparentColor(picture.Source, null);
        using var bitmap = SKBitmap.Decode(Convert.FromBase64String(png.Split(',')[1]));
        Assert.Equal(0, bitmap.GetPixel(bitmap.Width / 4, bitmap.Height / 2).Alpha);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(bitmap.Width * 3 / 4, bitmap.Height / 2));

        picture.Grayscale = true;
        picture.Angle = 135;
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        XElement svg = Assert.Single(XDocument.Load(saved).Descendants("SVGObject"));
        string xml = Encoding.UTF8.GetString(Convert.FromBase64String(svg.Attribute("SvgData")!.Value));
        Assert.DoesNotContain("DOCTYPE", xml);
        Assert.Contains("matrix(", xml);
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, options);
        var edited = Assert.IsType<PictureObject>(Assert.Single(reopened.Pages[0].Bands[0].Components));
        Assert.Equal(picture.Source, edited.Source);
        Assert.Equal(135, edited.Angle);
        Assert.True(edited.Grayscale);
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new ReportLayoutOptions());
        var context = new RenderContext { LayoutDocument = layout };
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("grayscale(1)", html);
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains("/Subtype /Image", Encoding.Latin1.GetString((await new PdfReportExporter().RenderAsync(context)).Content));
        using var page = SKBitmap.Decode((await new PngReportExporter().RenderAsync(context)).Content);
        Assert.Contains(page.Pixels, pixel => pixel.Red is > 10 and < 230 && pixel.Red == pixel.Green && pixel.Green == pixel.Blue);
    }

    /// <summary>拒绝脚本、外链、未知样式、错误路径及恶意视口，且宽松模式不保留危险正文。</summary>
    /// <param name="content">合成的额外 SVG 内容。</param>
    /// <returns>完成严格拒绝和宽松诊断两种模式的任务。</returns>
    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<image href='https://example.invalid/image.png'/>")]
    [InlineData("<g onload='alert(1)'/>")]
    [InlineData("<path d='M0 0L2 2' style='fill:url(https://example.invalid/)'/>")]
    [InlineData("<path d='M0 0 L10'/>")]
    [InlineData("<path d='M0 0 L10 10' transform='matrix(1,0,0,1,0,Infinity)'/>")]
    public async Task RejectsUnsupportedOrActiveContent(string content)
    {
        using var input = Template($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'><path d='M0 0L1 1'/>{content}</svg>");
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions();
        var report = await serializer.ReadAsync(input, options);
        Assert.Equal("FRX_SVG_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
        Assert.Empty(Assert.IsType<PictureObject>(Assert.Single(report.Pages[0].Bands[0].Components)).Source);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            serializer.ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true }));
    }

    /// <summary>包装单个静态 SVG 对象，测试不依赖外部模板、图片或商业程序集。</summary>
    /// <param name="xml">独立图形的 UTF-8 内容。</param>
    /// <returns>定位于开头的 FRX 流，由调用方释放。</returns>
    private static MemoryStream Template(string xml) => new(Encoding.UTF8.GetBytes($"""
        <Report><ReportPage Name="Page1"><ReportTitleBand Name="Title" Width="700" Height="160">
        <SVGObject Name="Logo" Width="150" Height="150" SvgData="{Convert.ToBase64String(Encoding.UTF8.GetBytes(xml))}"/>
        </ReportTitleBand></ReportPage></Report>
        """));
}

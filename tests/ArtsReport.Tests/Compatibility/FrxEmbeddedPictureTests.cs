using ArtsReport.Tests.Compatibility.Fpx;
using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility;

/// <summary>仅用合成的静态色块测试 FRX 图片，从模板属性一直检查到输出像素。</summary>
public sealed class FrxEmbeddedPictureTests
{
    /// <summary>验证两种原生画刷、虚拟从带底纹、翻转单元和偏移在重开后进入同一预览与打印样式。</summary>
    /// <returns>从最小 FRX 到 HTML 的往返验证任务。</returns>
    [Fact]
    public async Task TextureBrushesRoundTripAndRenderWithoutExternalSources()
    {
        string image = FpxPictureTests.Png();
        string xml = $"""
            <Report><ReportPage Name="Page"><DataBand Name="Parent" Height="80">
              <ShapeObject Name="Frame" Width="50" Height="40" Shape="RoundRectangle" Fill="Texture" Fill.ImageData="{image}"
                Fill.ImageWidth="18" Fill.ImageHeight="20" Fill.WrapMode="TileFlipXY" Fill.ImageOffsetX="-3"/>
              <TextObject Name="Text" Top="42" Width="120" Height="30" Text="Ink" TextFill="Texture" TextFill.ImageData="{image}"/>
              <DataBand Name="Stripe" Height="20" Fill="Texture" Fill.WrapMode="Clamp" Fill.ImageData="{image}"/>
            </DataBand></ReportPage></Report>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true });
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new ReportLoadOptions { RejectUnsupportedContent = true });
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new ReportLayoutOptions());
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(output.Content);
        Assert.Contains("background-size:36px 40px", html);
        Assert.Contains("background-position:-3px 0px", html);
        Assert.Contains("background-clip:text", html);
        Assert.Contains("background-repeat:no-repeat", html);
        Assert.Contains("data:image/svg+xml;base64,", html);
        Assert.Contains("data:image/png;base64," + image, html);
    }

    /// <summary>外链与活动内容不能成为背景画刷。</summary>
    /// <returns>严格读取在进入渲染之前拒绝外部内容。</returns>
    [Fact]
    public async Task TextureBrushRejectsExternalSource()
    {
        using var input = Template("""<TextObject Name="Unsafe" Fill="Texture" Fill.ImageData="https://example.invalid/tile.png"/>""");
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true }));
    }

    /// <summary>原生裸 Base64 经严格导入、保存和重开，保留全部像素字节和省略 SizeMode 时的等比缩放。</summary>
    /// <returns>两次准备和实际导出检查完成的任务。</returns>
    [Fact]
    public async Task NativePngSurvivesRoundTripAndRendersInColumnFooter()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "embedded-picture.frx");
        string original = XDocument.Load(path).Descendants("PictureObject").Single().Attribute("Image")!.Value;
        using var input = File.OpenRead(path);
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await serializer.ReadAsync(input, options);
        var picture = Assert.IsType<PictureObject>(Assert.Single(report.Pages[0].Bands[1].Components));
        Assert.Equal(PictureSourceKind.Base64, picture.SourceKind);
        Assert.Equal("data:image/png;base64," + original, picture.Source);
        Assert.Equal(PictureSizeMode.Contain, picture.SizeMode);
        Assert.Equal(PictureImageAlign.Center_Center, picture.ImageAlign);
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        var node = XDocument.Load(saved).Descendants("PictureObject").Single();
        Assert.Equal(original, node.Attribute("Image")?.Value);
        Assert.Null(node.Attribute("ImageLocation"));
        Assert.Null(node.Attribute("DataColumn"));
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, options);
        Assert.Empty(options.Diagnostics);
        foreach (var document in new[] { report, reopened })
        {
            var layout = await new ReportLayoutEngine().LayoutAsync(document, new ReportLayoutOptions());
            var component = Assert.Single(Assert.Single(layout.Pages).Bands.SelectMany(band => band.Components));
            Assert.Equal(10, component.Bounds.Left, 4);
            Assert.Equal(17.5, component.Bounds.Top, 4);
            Assert.Equal(picture.Source, Assert.IsType<PictureLayoutContent>(component.Content).Source);
            var context = new RenderContext { LayoutDocument = layout };
            var html = await new HtmlReportRenderer().RenderAsync(context);
            Assert.Contains(picture.Source, WebUtility.HtmlDecode(Encoding.UTF8.GetString(html.Content)));
            var pdf = await new PdfReportExporter().RenderAsync(context);
            Assert.Contains("/Subtype /Image", Encoding.Latin1.GetString(pdf.Content));
            using var png = SKBitmap.Decode((await new PngReportExporter().RenderAsync(context)).Content);
            // 合成图左上红色、右上绿色，取两点能区分缩放结果和原尺寸两像素的占位。
            Assert.True(png.GetPixel(53, 81) is { Red: > 180, Green: < 75, Blue: < 75 });
            Assert.True(png.GetPixel(98, 81) is { Green: > 180, Red: < 75, Blue: < 75 });
        }
    }

    /// <summary>图片字节只存入 Image，表达式及显式缩放独立保存。普通路径和字段沿用原来的属性。</summary>
    /// <returns>加载并核对保存节点的任务。</returns>
    [Fact]
    public async Task ExplicitSourcesAndSizeModesStayDistinct()
    {
        string image = FpxPictureTests.Png();
        using var input = Template($"""
            <PictureObject Name="Icon" SizeMode="Normal" Image=" {image} " ImageSourceExpression="[Photo]"/>
            <PictureObject Name="Legacy" Stretch="true" Image="{image}"/>
            <PictureObject Name="Path" ImageLocation="symbol.png"/>
            <PictureObject Name="Field" DataColumn="[Items.Photo]"/>
            """);
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true });
        var pictures = report.Pages[0].Bands[0].Components.Cast<PictureObject>().ToArray();
        Assert.Equal(PictureSizeMode.Normal, pictures[0].SizeMode);
        Assert.Equal(PictureSizeMode.Stretch, pictures[1].SizeMode);
        Assert.Equal("data:image/png;base64," + image, pictures[0].Source);
        pictures[1].Source = image;
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        var nodes = XDocument.Load(saved).Descendants("PictureObject").ToArray();
        Assert.Equal("[Photo]", nodes[0].Attribute("ImageSourceExpression")?.Value);
        Assert.Equal(image, nodes[1].Attribute("Image")?.Value);
        Assert.Equal("symbol.png", nodes[2].Attribute("ImageLocation")?.Value);
        Assert.Equal("[Items.Photo]", nodes[3].Attribute("DataColumn")?.Value);
    }

    /// <summary>一个来源槽无法无损保存两种来源，严格导入拒绝冲突，审阅时保留字段或内嵌图。</summary>
    /// <param name="attribute">与 Image 并存的字段或位置声明。</param>
    /// <param name="kind">宽松模式应保留的来源类型。</param>
    /// <returns>两种导入策略的冲突检查任务。</returns>
    [Theory]
    [InlineData("ImageLocation='unused.png'", PictureSourceKind.Base64)]
    [InlineData("DataColumn='[Items.Photo]'", PictureSourceKind.DataField)]
    public async Task AmbiguousSourcesHaveExplicitDiagnostics(string attribute, PictureSourceKind kind)
    {
        string image = FpxPictureTests.Png();
        using var input = Template($"<PictureObject Name='Logo' Image='{image}' {attribute}/>");
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions();
        var report = await serializer.ReadAsync(input, options);
        var picture = Assert.IsType<PictureObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        Assert.Equal(kind, picture.SourceKind);
        Assert.Equal(kind == PictureSourceKind.Base64 ? "data:image/png;base64," + image : "[Fields.Photo]", picture.Source);
        Assert.Equal("FRX_PICTURE_SOURCE_CONFLICT", Assert.Single(options.Diagnostics).Code);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            serializer.ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true }));
    }

    /// <summary>既有 JPEG 地址保留在 ImageLocation，伪装成 PNG 时保存必须在写入目标流之前失败。</summary>
    /// <returns>检查正确声明和错误声明的两次保存任务。</returns>
    [Fact]
    public async Task LegacyJpegIsNotRelabeledAsEmbeddedPng()
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(SKColors.Green);
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        string image = Convert.ToBase64String(jpeg.ToArray());
        using var input = Template("<PictureObject Name='Icon'/>");
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, new ReportLoadOptions());
        var picture = Assert.IsType<PictureObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        picture.SourceKind = PictureSourceKind.Base64;
        picture.Source = "data:image/jpeg;base64," + image;
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        var node = XDocument.Load(saved).Descendants("PictureObject").Single();
        Assert.Equal(picture.Source, node.Attribute("ImageLocation")?.Value);
        Assert.Null(node.Attribute("Image"));
        picture.Source = "data:image/png;base64," + image;
        using var rejected = new MemoryStream();
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            serializer.WriteAsync(report, rejected, new ReportSaveOptions()));
        Assert.Equal(0, rejected.Length);
    }

    /// <summary>错误格式、过大尺寸、截断或超过字节预算时，宽松模式提供脱敏定位，严格模式拒绝，均不回退到外部路径。</summary>
    /// <param name="kind">构造的损坏或超限类型。</param>
    /// <returns>两种导入策略均完成的任务。</returns>
    [Theory]
    [InlineData("malformed")]
    [InlineData("svg")]
    [InlineData("truncated")]
    [InlineData("pixels")]
    [InlineData("bytes")]
    public async Task InvalidImagesAreDiagnosedWithoutLeakingContent(string kind)
    {
        byte[] png = Convert.FromBase64String(FpxPictureTests.Png());
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 8193);
        string invalid = kind switch
        {
            "malformed" => "not_base64!",
            "svg" => Convert.ToBase64String("<svg/>"u8),
            "truncated" => FpxPictureTests.Png()[..^12],
            "pixels" => Convert.ToBase64String(png),
            _ => new string('A', 12 * 1024 * 1024),
        };
        using var input = Template($"""<PictureObject Name="Bad" Image="{invalid}" ImageLocation="unused.png"/>""");
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions();
        var report = await serializer.ReadAsync(input, options);
        Assert.Empty(Assert.IsType<PictureObject>(Assert.Single(report.Pages[0].Bands[0].Components)).Source);
        var diagnostic = Assert.Single(options.Diagnostics);
        Assert.Equal("FRX_PICTURE_IMAGE_INVALID", diagnostic.Code);
        Assert.Contains("PictureObject[Bad]", diagnostic.Path);
        Assert.True(diagnostic.Line > 0 && diagnostic.Column > 0);
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            serializer.ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true }));
        Assert.Contains(diagnostic.Code, error.Message);
        Assert.DoesNotContain(invalid, error.Message);
    }

    /// <summary>以独立数据带承载自编图片，保留 XML 行号供诊断断言。</summary>
    /// <param name="pictures">测试构造的图片节点。</param>
    /// <returns>由测试释放的 UTF-8 模板流。</returns>
    private static MemoryStream Template(string pictures) =>
        new(Encoding.UTF8.GetBytes($"<Report><ReportPage><DataBand DataSource=\"Items\">\n{pictures}\n</DataBand></ReportPage></Report>"));
}

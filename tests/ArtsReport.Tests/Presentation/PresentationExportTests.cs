using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Common.Presentation;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Presentation;

/// <summary>从文稿消费者的角度验证关系、页面和原生对象，防止仅凭文件签名认定完成导出。</summary>
public sealed class PresentationExportTests
{
    /// <summary>验证完整的 PPTX 包、母版版式关系、可编辑文本、嵌套偏移及嵌入媒体。</summary>
    [Fact]
    public async Task PptxValidatesWithOpenXmlAndKeepsEditableObjects()
    {
        var result = await new PresentationReportExporter(RenderFormat.Pptx).RenderAsync(Sample());
        Assert.Equal(RenderFormat.Pptx, result.Format);
        Assert.Equal("application/vnd.openxmlformats-officedocument.presentationml.presentation", result.ContentType);
        using var stream = new MemoryStream(result.Content);
        using var document = PresentationDocument.Open(stream, false);
        var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document).Take(10).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Select(e => $"{e.Part?.Uri} {e.Path?.XPath} {e.Description}")));
        var presentation = document.PresentationPart!;
        Assert.Equal(2, presentation.SlideParts.Count());
        Assert.Single(Assert.Single(presentation.SlideMasterParts).SlideLayoutParts);
        Assert.Equal(210 * 36000, presentation.Presentation.SlideSize!.Cx!.Value);
        Assert.Equal(297 * 36000, presentation.Presentation.SlideSize!.Cy!.Value);
        var first = presentation.SlideParts.Single(p => p.Uri.OriginalString.EndsWith("/slide1.xml", StringComparison.Ordinal));
        Assert.NotNull(first.SlideLayoutPart);
        Assert.Equal(2, first.ImageParts.Count());
        Assert.All(first.ImageParts, part => Assert.Equal("image/png", part.ContentType));
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace p = "http://schemas.openxmlformats.org/presentationml/2006/main";
        var xml = XElement.Parse(first.Slide.OuterXml);
        var text = xml.Descendants(a + "t").Select(t => t.Value).ToList();
        Assert.Contains("财务  月报 & <A> 🌏", text);
        Assert.Contains("第二行", text);
        Assert.Contains("合并", text);
        Assert.Contains("审核", text);
        Assert.DoesNotContain("仅打印", text);
        Assert.DoesNotContain("隐藏内容", text);
        Assert.Contains(xml.Descendants(a + "prstGeom"), x => (string?)x.Attribute("prst") == "diamond");
        var nested = xml.Descendants(p + "sp").Single(s => s.Descendants(a + "t").Any(t => t.Value == "第二行"));
        var offset = nested.Descendants(a + "off").Single();
        Assert.Equal(12 * 36000, (int)offset.Attribute("x")!);
        Assert.Equal(23 * 36000, (int)offset.Attribute("y")!);
        Assert.Equal("ctr", (string?)nested.Descendants(a + "pPr").First().Attribute("algn"));
        Assert.Equal(1250, (int)nested.Descendants(a + "rPr").First().Attribute("sz")!);
    }

    /// <summary>检查 ODF 首项存储、清单闭合、分页面尺寸、图形及文字样式关联。</summary>
    [Fact]
    public async Task OdpHasStoredMimeCompleteManifestAndIndividualMasterSizes()
    {
        const string mime = "application/vnd.oasis.opendocument.presentation";
        var result = await new PresentationReportExporter(RenderFormat.Odp).RenderAsync(Sample());
        Assert.Equal(mime, result.ContentType);
        Assert.Equal(RenderFormat.Odp, result.Format);
        Assert.Equal(0, BitConverter.ToUInt16(result.Content, 8));
        Assert.Equal(0, BitConverter.ToUInt16(result.Content, 28));
        using var archive = new ZipArchive(new MemoryStream(result.Content));
        Assert.Equal("mimetype", archive.Entries[0].FullName);
        using var reader = new StreamReader(archive.Entries[0].Open());
        Assert.Equal(mime, await reader.ReadToEndAsync());
        XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        XNamespace d = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        XNamespace link = "http://www.w3.org/1999/xlink";
        var manifest = ReadXml(archive, "META-INF/manifest.xml").Elements(m + "file-entry")
            .ToDictionary(e => (string)e.Attribute(m + "full-path")!, e => (string)e.Attribute(m + "media-type")!);
        Assert.Equal(mime, manifest["/"]);
        Assert.All(archive.Entries.Skip(1).Where(e => e.FullName != "META-INF/manifest.xml"), e => Assert.True(manifest.ContainsKey(e.FullName)));
        var styles = ReadXml(archive, "styles.xml");
        Assert.Equal(["210mm", "100mm"], styles.Descendants(style + "page-layout-properties").Select(x => (string)x.Attribute(fo + "page-width")!).ToArray());
        Assert.Equal(2, styles.Descendants(style + "master-page").Count());
        var content = ReadXml(archive, "content.xml");
        var slides = content.Descendants(d + "page").ToList();
        Assert.Equal(2, slides.Count);
        Assert.NotEqual((string?)slides[0].Attribute(d + "master-page-name"), (string?)slides[1].Attribute(d + "master-page-name"));
        Assert.Contains("第二行", slides[0].Value);
        Assert.Contains("合并", slides[0].Value);
        Assert.DoesNotContain("隐藏内容", content.Value);
        Assert.Single(slides[0].Elements(d + "polygon"));
        Assert.NotEmpty(slides[0].Elements(d + "line"));
        var images = slides[0].Descendants(d + "image").ToList();
        Assert.Equal(2, images.Count);
        foreach (var image in images)
        {
            string path = (string)image.Attribute(link + "href")!;
            Assert.StartsWith("Pictures/", path);
            Assert.Equal("image/png", manifest[path]);
            Assert.NotNull(archive.GetEntry(path));
        }
        var names = content.Descendants(style + "style").Select(e => (string)e.Attribute(style + "name")!).ToHashSet();
        Assert.All(content.Descendants().Attributes(d + "style-name"), a => Assert.Contains(a.Value, names));
    }

    /// <summary>验证打印与导出分别过滤整棵容器子树，排除的媒体不得残留在包内。</summary>
    /// <param name="format">演示文稿格式。</param>
    [Theory]
    [InlineData(RenderFormat.Pptx)]
    [InlineData(RenderFormat.Odp)]
    public async Task PurposeFilteringPrecedesMediaCollection(RenderFormat format)
    {
        var context = Sample();
        var renderer = new PresentationReportExporter(format);
        foreach (var purpose in new[] { RenderPurpose.Export, RenderPurpose.Print })
        {
            context.Purpose = purpose;
            var result = await renderer.RenderAsync(context);
            using var archive = new ZipArchive(new MemoryStream(result.Content));
            var xml = ReadXml(archive, format == RenderFormat.Pptx ? "ppt/slides/slide1.xml" : "content.xml").ToString();
            Assert.Equal(purpose == RenderPurpose.Print, xml.Contains("仅打印", StringComparison.Ordinal));
            Assert.Equal(purpose == RenderPurpose.Export, xml.Contains("仅导出", StringComparison.Ordinal));
            Assert.DoesNotContain("隐藏内容", xml);
            Assert.DoesNotContain("secret.invalid", xml);
            Assert.Equal(purpose == RenderPurpose.Export ? 2 : 3, archive.Entries.Count(e => e.FullName.EndsWith(".png", StringComparison.Ordinal)));
        }
    }

    /// <summary>拒绝无效尺寸、超大合并区域和取消请求，空文档仍生成可打开的空白页。</summary>
    /// <param name="format">演示文稿格式。</param>
    [Theory]
    [InlineData(RenderFormat.Pptx)]
    [InlineData(RenderFormat.Odp)]
    public async Task InvalidGeometryAndCancellationAreRejected(RenderFormat format)
    {
        var renderer = new PresentationReportExporter(format);
        var context = new RenderContext();
        var result = await renderer.RenderAsync(context);
        using var archive = new ZipArchive(new MemoryStream(result.Content));
        Assert.NotNull(archive.GetEntry(format == RenderFormat.Pptx ? "ppt/slides/slide1.xml" : "content.xml"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync(context, new CancellationToken(true)));
        context.LayoutDocument.Pages.Add(new ReportLayoutPage { Width = double.NaN, Height = 200 });
        await Assert.ThrowsAsync<ReportRenderingException>(() => renderer.RenderAsync(context));
        context = Sample();
        var table = context.LayoutDocument.Pages[0].Bands[0].Components.Select(c => c.Content).OfType<TableLayoutContent>().Single();
        table.Rows[0].Cells[0].ColumnSpan = int.MaxValue;
        await Assert.ThrowsAsync<ReportRenderingException>(() => renderer.RenderAsync(context));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PresentationReportExporter(RenderFormat.Pdf));
    }

    /// <summary>读取实际 ZIP 条目中的 XML，不依赖产品内部写入方法。</summary>
    /// <param name="package">文档包。</param>
    /// <param name="path">部件名称。</param>
    /// <returns>部件根元素。</returns>
    private static XElement ReadXml(ZipArchive package, string path)
    {
        using var stream = package.GetEntry(path)!.Open();
        return XElement.Load(stream);
    }

    /// <summary>构造有混合纸张、容器、合并表格、图片和用途限制的双页文稿。</summary>
    /// <returns>可重复导出的布局快照。</returns>
    private static RenderContext Sample()
    {
        var barcode = new BarcodeLayoutContent { Value = "12345", Modules = [true, false, true, true, false, true], ShowText = true };
        Assert.True(BarcodePngEncoder.TryEncode(barcode, out byte[] png));
        var picture = new PictureLayoutContent { Source = "data:image/png;base64," + Convert.ToBase64String(png),
            SourceKind = PictureSourceKind.Base64, SizeMode = PictureSizeMode.Contain, Transparency = 0.2 };
        var child = new LayoutComponent
        {
            Bounds = new(2, 3, 90, 16), FontSize = 12.5, FontFamily = "Microsoft YaHei", Bold = true, Foreground = "#2050A0",
            Content = new TextLayoutContent { Text = "财务  月报 & <A> 🌏\u0001\r\n第二行", HorizontalAlignment = TextHorizontalAlignment.Center },
        };
        var table = new TableLayoutContent
        {
            ColumnWidths = [20, 40, 20],
            Rows =
            [
                new() { Height = 9, Cells = [new() { Text = "合并", RowSpan = 2, ColumnSpan = 2, Background = "#FFDD00" }, new() { Text = "A" }] },
                new() { Height = 7, Cells = [new() { Text = "B" }] },
            ],
        };
        var band = new LayoutBand
        {
            Components =
            [
                new() { Bounds = new(10, 20, 110, 30), Content = new ContainerLayoutContent { Components = [child] } },
                new() { Bounds = new(10, 60, 80, 16), Content = table },
                new() { Bounds = new(15, 85, 40, 15), Content = barcode },
                new() { Bounds = new(65, 85, 30, 20), Content = picture },
                new() { Bounds = new(12, 110, 40, 30), Content = new ShapeLayoutContent { Kind = ShapeKind.Diamond, FillColor = "#101820" } },
                new() { Bounds = new(40, 145, 100, 0), Content = new LineLayoutContent { DashPattern = [1, 2] } },
                new() { Bounds = new(20, 150, 50, 20), Printable = false, Content = new TextLayoutContent { Text = "仅导出" } },
                new() { Bounds = new(20, 175, 50, 20), IsVisible = false, Content = new TextLayoutContent { Text = "隐藏内容" } },
                new() { Bounds = new(20, 200, 50, 20), Content = new PictureLayoutContent { Source = "https://secret.invalid/file.png", SourceKind = PictureSourceKind.Url } },
                new() { Bounds = new(5, 230, 80, 50), Exportable = false, Content = new ContainerLayoutContent
                    { Components = [new() { Bounds = new(0, 0, 40, 10), Content = new TextLayoutContent { Text = "仅打印" } },
                        new() { Bounds = new(0, 15, 50, 20), Content = picture }] } },
            ],
        };
        return new()
        {
            Title = "季度报告 & 附件", Author = "测试",
            LayoutDocument = new() { Pages = [new() { Width = 210, Height = 297, Bands = [band], Watermark = new() { Text = "审核" } },
                new() { Width = 100, Height = 60 }] },
        };
    }
}

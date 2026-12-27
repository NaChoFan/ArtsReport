using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>通过正式渲染入口检查原生图片资源、独立图层及毫米几何，不以截图代替包检查。</summary>
public sealed class OdsPictureTests
{
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

    /// <summary>实际编码决定资源扩展名与manifest；NativeImageFormat声明不重编码已准备字节。</summary>
    [Theory]
    [InlineData(false, "png", "image/png")]
    [InlineData(true, "jpg", "image/jpeg")]
    public async Task NativeImageBytesAndManifestSurviveAcrossSheets(bool jpeg, string extension, string mime)
    {
        byte[] bytes = Image(jpeg); string source = "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
        PictureLayoutContent picture = new() { Source = source, SizeMode = PictureSizeMode.Stretch, NativeImageFormat = "Bmp" };
        ReportLayoutDocument layout = new() { Pages = Enumerable.Range(0, 2).Select(_ => new ReportLayoutPage
        { Width = 100, Height = 100, Bands = [new() { Components = [Frame(picture)] }] }).ToList() };
        var result = await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = layout });
        using ZipArchive zip = Open(result.Content);
        var resources = zip.Entries.Where(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)).ToArray();
        ZipArchiveEntry resource = Assert.Single(resources); Assert.EndsWith("." + extension, resource.FullName);
        using MemoryStream copy = new(); using (Stream input = resource.Open()) input.CopyTo(copy); Assert.Equal(bytes, copy.ToArray());
        XDocument content = Read(zip, "content.xml"); var images = content.Descendants(Draw + "image").ToArray();
        Assert.Equal(2, images.Length); Assert.All(images, image =>
        {
            Assert.Equal(resource.FullName, image.Attribute(Xlink + "href")?.Value);
            Assert.Equal("simple", image.Attribute(Xlink + "type")?.Value);
            Assert.Equal("embed", image.Attribute(Xlink + "show")?.Value);
            Assert.Equal("onLoad", image.Attribute(Xlink + "actuate")?.Value);
            Assert.Equal(mime, image.Attribute(Draw + "mime-type")?.Value);
            Assert.Equal(Table + "shapes", image.Parent!.Parent!.Name);
            AssertGeometry(image.Parent!, "5mm", "6mm", "24mm", "26mm");
        });
        Assert.Equal(2, content.Descendants(Table + "table").Count());
        XElement manifest = Assert.Single(Read(zip, "META-INF/manifest.xml").Descendants(Manifest + "file-entry")
            .Where(entry => entry.Attribute(Manifest + "full-path")?.Value == resource.FullName));
        Assert.Equal(mime, manifest.Attribute(Manifest + "media-type")?.Value);
        Assert.Equal("Bmp", picture.NativeImageFormat); Assert.Equal(source, picture.Source);
    }

    /// <summary>等比完整显示在内边距后的区域按九宫格定位，图片像素2:1不应被拉伸为正方形。</summary>
    [Theory]
    [InlineData(PictureImageAlign.None, "6mm", "8mm")]
    [InlineData(PictureImageAlign.Top_Left, "6mm", "8mm")]
    [InlineData(PictureImageAlign.Top_Center, "6mm", "8mm")]
    [InlineData(PictureImageAlign.Top_Right, "6mm", "8mm")]
    [InlineData(PictureImageAlign.Center_Left, "6mm", "13mm")]
    [InlineData(PictureImageAlign.Center_Center, "6mm", "13mm")]
    [InlineData(PictureImageAlign.Center_Right, "6mm", "13mm")]
    [InlineData(PictureImageAlign.Bottom_Left, "6mm", "18mm")]
    [InlineData(PictureImageAlign.Bottom_Center, "6mm", "18mm")]
    [InlineData(PictureImageAlign.Bottom_Right, "6mm", "18mm")]
    public async Task ContainKeepsAspectRatioPaddingAndVerticalAlignment(PictureImageAlign alignment, string x, string y)
    {
        PictureLayoutContent picture = Plain(); picture.SizeMode = PictureSizeMode.Contain; picture.ImageAlign = alignment;
        picture.PaddingLeft = 1; picture.PaddingTop = 2; picture.PaddingRight = 3; picture.PaddingBottom = 4;
        var result = await Export([Frame(picture, new(5, 6, 24, 26))]); using ZipArchive zip = Open(result.Content);
        AssertGeometry(Read(zip, "content.xml").Descendants(Draw + "frame").Single(), x, y, "20mm", "10mm");
    }

    /// <summary>窄图片在横向余白内应用右对齐，容器后代使用绝对偏移；隐藏对象不解码。</summary>
    [Fact]
    public async Task HorizontalAlignmentContainerOffsetsAndHiddenImagesAreRespected()
    {
        PictureLayoutContent picture = Plain(); picture.SizeMode = PictureSizeMode.Contain; picture.ImageAlign = PictureImageAlign.Bottom_Right;
        LayoutComponent child = Frame(picture, new(5, 6, 40, 10));
        var result = await Export([new() { Bounds = new(10, 20, 60, 60), Content = new ContainerLayoutContent { Components = [child,
            new() { IsVisible = false, Content = new PictureLayoutContent { Source = "bad" } }] } }]);
        using ZipArchive zip = Open(result.Content); AssertGeometry(Read(zip, "content.xml").Descendants(Draw + "frame").Single(), "35mm", "26mm", "20mm", "10mm");
    }

    /// <summary>横向余白必须独立应用左、中、右对齐，不能只覆盖没有横向余白的用例。</summary>
    [Theory]
    [InlineData(PictureImageAlign.Top_Left, "5mm")]
    [InlineData(PictureImageAlign.Center_Center, "15mm")]
    [InlineData(PictureImageAlign.Bottom_Right, "25mm")]
    public async Task HorizontalWhitespaceUsesDeclaredAlignment(PictureImageAlign alignment, string x)
    {
        PictureLayoutContent picture = Plain(); picture.SizeMode = PictureSizeMode.Contain; picture.ImageAlign = alignment;
        var result = await Export([Frame(picture, new(5, 6, 40, 10))]); using ZipArchive zip = Open(result.Content);
        AssertGeometry(Read(zip, "content.xml").Descendants(Draw + "frame").Single(), x, "6mm", "20mm", "10mm");
    }

    /// <summary>静态GIF及BMP仍保留实际编码，不能因扩展名猜测而写成PNG部件。</summary>
    [Theory]
    [InlineData(false, "gif", "image/gif")]
    [InlineData(true, "bmp", "image/bmp")]
    public async Task OtherValidatedRasterEncodingsRemainNative(bool bmp, string extension, string mime)
    {
        byte[] bytes;
        if (bmp)
        {
            bytes = new byte[58]; bytes[0] = (byte)'B'; bytes[1] = (byte)'M';
            void Int(int offset, int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, 4), value);
            Int(2, bytes.Length); Int(10, 54); Int(14, 40); Int(18, 1); Int(22, 1); bytes[26] = 1; bytes[28] = 24; Int(34, 4); bytes[54] = 255;
        }
        else bytes = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
        PictureLayoutContent picture = new() { Source = "data:" + mime + ";base64," + Convert.ToBase64String(bytes), SizeMode = PictureSizeMode.Stretch };
        var result = await Export([Frame(picture)]); using ZipArchive zip = Open(result.Content);
        var entry = Assert.Single(zip.Entries.Where(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)));
        Assert.EndsWith("." + extension, entry.FullName); using MemoryStream copy = new(); using (Stream input = entry.Open()) input.CopyTo(copy);
        Assert.Equal(bytes, copy.ToArray()); Assert.Equal(mime, Read(zip, "content.xml").Descendants(Draw + "image").Single().Attribute(Draw + "mime-type")?.Value);
    }

    /// <summary>原尺寸按统一96dpi转换毫米，适配区足够时不随组件缩放。</summary>
    [Fact]
    public async Task NormalUsesPixelsAsPhysicalMillimeters()
    {
        PictureLayoutContent picture = Plain(); picture.SizeMode = PictureSizeMode.Normal;
        var result = await Export([Frame(picture, new(5, 6, 30, 30))]); using ZipArchive zip = Open(result.Content);
        AssertGeometry(Read(zip, "content.xml").Descendants(Draw + "frame").Single(), "5mm", "6mm", "5.291667mm", "2.645833mm");
    }

    /// <summary>图片可覆盖前置原生格并保持图片之间的源层序；未知文本覆盖关系不能静默颠倒。</summary>
    [Fact]
    public async Task ImagesOverlayEarlierCellsAndKeepDrawingOrder()
    {
        LayoutComponent text = new() { Bounds = new(5, 6, 24, 26), Content = new TextLayoutContent { Text = "底层文字" } };
        var result = await Export([text, Frame(Plain()), Frame(Plain())]); using ZipArchive zip = Open(result.Content);
        XElement table = Read(zip, "content.xml").Descendants(Table + "table").Single();
        Assert.Equal(Table + "shapes", table.Elements().First().Name);
        Assert.Contains("底层文字", table.Value);
        Assert.Equal(new[] { "0", "1" }, table.Descendants(Draw + "frame").Select(frame => frame.Attribute(Draw + "z-index")!.Value));
        Assert.All(table.Descendants(Draw + "frame"), frame => Assert.Equal("false", frame.Attribute(Table + "table-background")?.Value));
    }

    /// <summary>后置文字不能被提升在原生图片之下，尚无文字绘图层时须拒绝。</summary>
    [Fact]
    public async Task TextAfterOverlappingImageIsExplicitlyRejected()
    {
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export([Frame(Plain()), new() { Bounds = new(5, 6, 24, 26), Content = new TextLayoutContent { Text = "前景文字" } }]));
    }

    /// <summary>未实现的裁剪、效果及无效几何都明确失败，不能产生空图或悄然丢失视觉属性。</summary>
    [Theory]
    [InlineData("cover")][InlineData("normal-crop")][InlineData("angle")][InlineData("gray-rotated")][InlineData("opacity-tiled")]
    [InlineData("tile")][InlineData("shape")][InlineData("key")][InlineData("padding")][InlineData("padding-nan")]
    [InlineData("empty-area")][InlineData("bad-mode")][InlineData("bad-align")][InlineData("negative")][InlineData("infinite")]
    [InlineData("background")][InlineData("border")][InlineData("url")][InlineData("file")][InlineData("bad-data")][InlineData("mime")]
    public async Task UnsupportedOrInvalidPicturesFailBeforePublishing(string variant)
    {
        PictureLayoutContent picture = Plain(); LayoutComponent component = Frame(picture);
        switch (variant)
        {
            case "cover": picture.SizeMode = PictureSizeMode.Cover; break;
            case "normal-crop": picture.SizeMode = PictureSizeMode.Normal; component.Bounds = new(5, 6, 1, 1); break;
            case "angle": picture.Angle = 90; break;
            case "gray-rotated": picture.Grayscale = true; picture.Angle = 90; break;
            case "opacity-tiled": picture.Transparency = .5; picture.Tile = true; break;
            case "tile": picture.Tile = true; break;
            case "shape": picture.Shape = PictureShape.Ellipse; break;
            case "key": picture.TransparentColor = "#ffffff"; break;
            case "padding": picture.PaddingLeft = -1; break;
            case "padding-nan": picture.PaddingLeft = double.NaN; break;
            case "empty-area": picture.PaddingLeft = 30; break;
            case "bad-mode": picture.SizeMode = (PictureSizeMode)99; break;
            case "bad-align": picture.ImageAlign = (PictureImageAlign)99; break;
            case "negative": component.Bounds = new(-1, 0, 24, 26); break;
            case "infinite": component.Bounds = new(0, 0, double.PositiveInfinity, 26); break;
            case "background": component.Background = "#ffffff"; break;
            case "border": component.BorderLines = ReportBorderLines.All; break;
            case "url": picture.Source = "https://example.invalid/picture.png"; break;
            case "file": picture.Source = "Z:/not-read/picture.png"; break;
            case "bad-data": picture.Source = "data:image/png;base64,AAAA"; break;
            case "mime": picture.Source = picture.Source.Replace("image/png", "image/jpeg", StringComparison.Ordinal); break;
        }
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component]));
    }

    /// <summary>合成位图仅供验证，编码字节不含外部资源。</summary>
    private static byte[] Image(bool jpeg = false)
    {
        using SKBitmap bitmap = new(20, 10); bitmap.Erase(SKColors.CornflowerBlue);
        using SKImage image = SKImage.FromBitmap(bitmap); using SKData data = image.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>创建默认无特效的嵌入图片。</summary>
    private static PictureLayoutContent Plain() => new() { Source = "data:image/png;base64," + Convert.ToBase64String(Image()), SizeMode = PictureSizeMode.Stretch };
    /// <summary>构造有明确物理尺寸的图片组件。</summary>
    private static LayoutComponent Frame(PictureLayoutContent picture, LayoutRectangle? bounds = null) => new() { Bounds = bounds ?? new(5, 6, 24, 26), Content = picture };
    /// <summary>同一集合内组件放在一页；多元素复用检查单独构造双页。</summary>
    private static Task<RenderResult> Export(List<LayoutComponent> components) => ReportRenderServiceFactory.CreateDefault().RenderAsync(new()
    { Format = RenderFormat.Ods, LayoutDocument = new() { Pages = [new() { Width = 100, Height = 100, Bands = [new() { Components = components }] }] } });
    /// <summary>读取实际ZIP部件。</summary>
    private static XDocument Read(ZipArchive zip, string path) { using Stream stream = zip.GetEntry(path)!.Open(); return XDocument.Load(stream); }
    /// <summary>只读打开产物。</summary>
    private static ZipArchive Open(byte[] content) => new(new MemoryStream(content), ZipArchiveMode.Read);
    /// <summary>检查图片frame的全部物理坐标与尺寸。</summary>
    private static void AssertGeometry(XElement frame, string x, string y, string width, string height)
    {
        Assert.Equal(x, frame.Attribute(Svg + "x")?.Value); Assert.Equal(y, frame.Attribute(Svg + "y")?.Value);
        Assert.Equal(width, frame.Attribute(Svg + "width")?.Value); Assert.Equal(height, frame.Attribute(Svg + "height")?.Value);
    }
}

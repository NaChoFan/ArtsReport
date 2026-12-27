using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>从正式入口验证原生裁剪的物理原图坐标，区分裁剪值与输出框毫米值。</summary>
public sealed class OdsPictureCropTests
{
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0", Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0", Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

    /// <summary>Cover按像素比例填满，横向裁剪用原图物理长度并保留九宫格分配。</summary>
    [Theory]
    [InlineData(PictureImageAlign.None, "rect(0mm, 15mm, 0mm, 0mm)")]
    [InlineData(PictureImageAlign.Top_Left, "rect(0mm, 15mm, 0mm, 0mm)")]
    [InlineData(PictureImageAlign.Top_Center, "rect(0mm, 7.5mm, 0mm, 7.5mm)")]
    [InlineData(PictureImageAlign.Top_Right, "rect(0mm, 0mm, 0mm, 15mm)")]
    [InlineData(PictureImageAlign.Center_Left, "rect(0mm, 15mm, 0mm, 0mm)")]
    [InlineData(PictureImageAlign.Center_Center, "rect(0mm, 7.5mm, 0mm, 7.5mm)")]
    [InlineData(PictureImageAlign.Center_Right, "rect(0mm, 0mm, 0mm, 15mm)")]
    [InlineData(PictureImageAlign.Bottom_Left, "rect(0mm, 15mm, 0mm, 0mm)")]
    [InlineData(PictureImageAlign.Bottom_Center, "rect(0mm, 7.5mm, 0mm, 7.5mm)")]
    [InlineData(PictureImageAlign.Bottom_Right, "rect(0mm, 0mm, 0mm, 15mm)")]
    public async Task CoverHorizontalCropUsesIntrinsicSize(PictureImageAlign align, string clip)
    {
        await Verify(OdsImageData.Png(), "image/png", PictureSizeMode.Cover, align, new(5, 6, 10, 20), clip);
    }

    /// <summary>纵向裁剪独立应用上、中、下对齐，不能把左右顺序误用到上下。</summary>
    [Theory]
    [InlineData(PictureImageAlign.Top_Left, "rect(0mm, 0mm, 15mm, 0mm)")]
    [InlineData(PictureImageAlign.Center_Center, "rect(7.5mm, 0mm, 7.5mm, 0mm)")]
    [InlineData(PictureImageAlign.Bottom_Right, "rect(15mm, 0mm, 0mm, 0mm)")]
    public async Task CoverVerticalCropUsesDeclaredAlignment(PictureImageAlign align, string clip) =>
        await Verify(OdsImageData.Png(20, 40), "image/png", PictureSizeMode.Cover, align, new(5, 6, 20, 10), clip);

    /// <summary>不等轴分辨率逐轴换算，保留布局按像素宽高比计算的目标区域。</summary>
    [Fact]
    public async Task UnequalDensityUsesEachOriginalAxis() =>
        await Verify(OdsImageData.Png(yPpm: 1000), "image/png", PictureSizeMode.Cover, PictureImageAlign.Center_Center, new(5, 6, 10, 20), "rect(0mm, 7.5mm, 0mm, 7.5mm)");

    /// <summary>JPEG每英寸/厘米密度和BMP每米密度均不以96dpi替代；字节保持原编码。</summary>
    [Theory]
    [InlineData("jpeg-inch", "image/jpeg", "rect(0mm, 3.81mm, 0mm, 3.81mm)")]
    [InlineData("jpeg-cm", "image/jpeg", "rect(0mm, 3.75mm, 0mm, 3.75mm)")]
    [InlineData("bmp", "image/bmp", "rect(0mm, 7.5mm, 0mm, 7.5mm)")]
    public async Task OtherPhysicalDensityFormatsArePreserved(string kind, string mime, string clip)
    {
        byte[] bytes = kind switch { "jpeg-inch" => OdsImageData.Jpeg(), "jpeg-cm" => OdsImageData.Jpeg(2, 40, 40), _ => OdsImageData.Bmp() };
        await Verify(bytes, mime, PictureSizeMode.Cover, PictureImageAlign.Center_Center, new(5, 6, 10, 20), clip);
    }

    /// <summary>Normal保持统一96dpi布局尺寸，超出内容区时裁剪而非将整张图压扁到内容框。</summary>
    [Fact]
    public async Task OversizedNormalKeepsOriginalLayoutScale() =>
        await Verify(OdsImageData.Png(96, 48, 9600, 9600), "image/png", PictureSizeMode.Normal, PictureImageAlign.Center_Center,
            new(5, 6, 10, 5), "rect(1.515748mm, 3.031496mm, 1.515748mm, 3.031496mm)");

    /// <summary>仅一轴需要裁剪时，另一轴较小的原尺寸仍按对齐保留，不能撑满内容区域。</summary>
    [Fact]
    public async Task NormalCanCropOneAxisWithoutStretchingTheOther()
    {
        var result = await Export(OdsImageData.Png(96, 48, 9600, 9600), "image/png", PictureSizeMode.Normal, PictureImageAlign.Bottom_Right, new(5, 6, 10, 20));
        using ZipArchive zip = Open(result.Content); XElement frame = Read(zip).Descendants(Draw + "frame").Single();
        Assert.Equal("5mm", frame.Attribute(Svg + "x")?.Value); Assert.Equal("13.3mm", frame.Attribute(Svg + "y")?.Value);
        Assert.Equal("10mm", frame.Attribute(Svg + "width")?.Value); Assert.Equal("12.7mm", frame.Attribute(Svg + "height")?.Value);
        Assert.Equal("rect(0mm, 0mm, 0mm, 6.062992mm)", Clip(Read(zip), frame));
    }

    /// <summary>没有真实裁剪时不依赖原图物理元数据，Cover同宽高比及旧Stretch/Contain/Normal继续可用。</summary>
    [Theory]
    [InlineData(PictureSizeMode.Stretch)][InlineData(PictureSizeMode.Contain)][InlineData(PictureSizeMode.Normal)][InlineData(PictureSizeMode.Cover)]
    public async Task UncroppedImagesDoNotRequireDensity(PictureSizeMode mode)
    {
        var result = await Export(OdsImageData.Png(variant: "missing"), "image/png", mode, PictureImageAlign.None, new(5, 6, 40, 20));
        using ZipArchive zip = Open(result.Content); XElement content = Read(zip).Root!; XElement frame = content.Descendants(Draw + "frame").Single();
        Assert.Null(Clip(content.Document!, frame));
    }

    /// <summary>裁剪相交的是内边距后的内容区，不把组件留白当作图片可见部分。</summary>
    [Fact]
    public async Task PaddingDefinesTheVisibleCropViewport()
    {
        var result = await Export(OdsImageData.Png(), "image/png", PictureSizeMode.Cover, PictureImageAlign.Center_Center, new(5, 6, 14, 26), true);
        using ZipArchive zip = Open(result.Content); XDocument content = Read(zip); XElement frame = content.Descendants(Draw + "frame").Single();
        Assert.Equal("6mm", frame.Attribute(Svg + "x")?.Value); Assert.Equal("8mm", frame.Attribute(Svg + "y")?.Value);
        Assert.Equal("10mm", frame.Attribute(Svg + "width")?.Value); Assert.Equal("20mm", frame.Attribute(Svg + "height")?.Value);
        Assert.Equal("rect(0mm, 7.5mm, 0mm, 7.5mm)", Clip(content, frame));
    }

    /// <summary>同裁剪样式跨表复用；同一资源的未裁剪实例不被裁剪样式污染。</summary>
    [Fact]
    public async Task CroppedAndUncroppedInstancesHaveIndependentSharedStyles()
    {
        string source = OdsImageData.Source(OdsImageData.Png()); ReportLayoutDocument layout = new() { Pages = Enumerable.Range(0, 2).Select(page => new ReportLayoutPage
        { Width = 100, Height = 100, Bands = [new() { Components = new[] { PictureSizeMode.Cover, PictureSizeMode.Stretch }.Select((mode, index) => new LayoutComponent
        { Bounds = new(5 + index * 20, 6, 10, 20), Content = new PictureLayoutContent { Source = source, SizeMode = mode, ImageAlign = PictureImageAlign.Center_Center } }).ToList() }] }).ToList() };
        var result = await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = layout });
        using ZipArchive zip = Open(result.Content); XDocument content = Read(zip); var frames = content.Descendants(Draw + "frame").ToArray();
        Assert.Equal(4, frames.Length); Assert.Equal(frames[0].Attribute(Draw + "style-name")?.Value, frames[2].Attribute(Draw + "style-name")?.Value);
        Assert.Equal(frames[1].Attribute(Draw + "style-name")?.Value, frames[3].Attribute(Draw + "style-name")?.Value);
        Assert.NotEqual(frames[0].Attribute(Draw + "style-name")?.Value, frames[1].Attribute(Draw + "style-name")?.Value);
        Assert.NotNull(Clip(content, frames[0])); Assert.Null(Clip(content, frames[1])); Assert.Single(zip.Entries.Where(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)));
    }

    /// <summary>Contain的小数尾差不能制造不存在的裁剪并要求未声明的原图分辨率。</summary>
    [Fact]
    public async Task FloatingPointContainDoesNotRequireUnnecessaryDensity()
    {
        var result = await Export(OdsImageData.Png(variant: "missing"), "image/png", PictureSizeMode.Contain, PictureImageAlign.Center_Center, new(5.3, 6.7, 23.71, 31.48));
        using ZipArchive zip = Open(result.Content); XDocument content = Read(zip); Assert.Null(Clip(content, content.Descendants(Draw + "frame").Single()));
    }

    /// <summary>裁剪量序列化后两侧总和等于原宽会变成空图，即使输出框正宽高也必须拒绝。</summary>
    [Fact]
    public async Task CropThatRoundsToAnEmptyOriginalRegionIsRejected() => await Assert.ThrowsAsync<ReportRenderingException>(() =>
        Export(OdsImageData.Png(), "image/png", PictureSizeMode.Cover, PictureImageAlign.Center_Center, new(5, 6, .00001, 1000)));

    /// <summary>缺失/坏密度、Exif冲突和客户端将忽略的极端裁剪不能用假定96dpi蒙混通过。</summary>
    [Theory]
    [InlineData("missing")][InlineData("unitless")][InlineData("zero")][InlineData("crc")][InlineData("duplicate")][InlineData("late")]
    [InlineData("exif")][InlineData("jpeg-unitless")][InlineData("jpeg-zero")][InlineData("jpeg-exif")][InlineData("bmp-zero")][InlineData("bmp-negative")][InlineData("excessive")]
    public async Task AmbiguousOrInvalidPhysicalSizeIsExplicitlyRejected(string kind)
    {
        (byte[] bytes, string mime) = kind switch
        {
            "zero" => (OdsImageData.Png(xPpm: 0), "image/png"),
            "jpeg-unitless" => (OdsImageData.Jpeg(0), "image/jpeg"),
            "jpeg-zero" => (OdsImageData.Jpeg(x: 0), "image/jpeg"),
            "jpeg-exif" => (OdsImageData.Jpeg(app1: true), "image/jpeg"),
            "bmp-zero" => (OdsImageData.Bmp(0), "image/bmp"),
            "bmp-negative" => (OdsImageData.Bmp(-1), "image/bmp"),
            "excessive" => (OdsImageData.Png(xPpm: 1, yPpm: 1), "image/png"),
            _ => (OdsImageData.Png(variant: kind), "image/png")
        };
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export(bytes, mime, PictureSizeMode.Cover, PictureImageAlign.Center_Center, new(5, 6, 10, 20)));
    }

    /// <summary>检查真实包中的frame、graphic样式与原始资源，而非只断言内部规划器返回值。</summary>
    private static async Task Verify(byte[] bytes, string mime, PictureSizeMode mode, PictureImageAlign align, LayoutRectangle bounds, string clip)
    {
        var result = await Export(bytes, mime, mode, align, bounds); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        XElement frame = content.Descendants(Draw + "frame").Single();
        Assert.Equal(bounds.Left.ToString(System.Globalization.CultureInfo.InvariantCulture) + "mm", frame.Attribute(Svg + "x")?.Value);
        Assert.Equal(bounds.Top.ToString(System.Globalization.CultureInfo.InvariantCulture) + "mm", frame.Attribute(Svg + "y")?.Value);
        Assert.Equal(bounds.Width.ToString(System.Globalization.CultureInfo.InvariantCulture) + "mm", frame.Attribute(Svg + "width")?.Value);
        Assert.Equal(bounds.Height.ToString(System.Globalization.CultureInfo.InvariantCulture) + "mm", frame.Attribute(Svg + "height")?.Value);
        Assert.Equal(clip, Clip(content, frame));
        ZipArchiveEntry resource = Assert.Single(zip.Entries.Where(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)));
        using MemoryStream copy = new(); using (Stream input = resource.Open()) input.CopyTo(copy); Assert.Equal(bytes, copy.ToArray());
    }

    /// <summary>按真实样式引用读取裁剪，避免默认样式恰巧正确掩盖未引用的定义。</summary>
    private static string? Clip(XDocument document, XElement frame) => document.Descendants(Style + "style")
        .Single(style => style.Attribute(Style + "name")?.Value == frame.Attribute(Draw + "style-name")!.Value)
        .Element(Style + "graphic-properties")?.Attribute(Fo + "clip")?.Value;
    /// <summary>正式默认渲染服务消费合成准备图片。</summary>
    private static Task<RenderResult> Export(byte[] bytes, string mime, PictureSizeMode mode, PictureImageAlign align, LayoutRectangle bounds, bool padded = false) =>
        ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = new() { Pages = [new() { Width = 100, Height = 100,
            Bands = [new() { Components = [new() { Bounds = bounds, Content = new PictureLayoutContent { Source = OdsImageData.Source(bytes, mime), SizeMode = mode, ImageAlign = align,
                PaddingLeft = padded ? 1 : 0, PaddingTop = padded ? 2 : 0, PaddingRight = padded ? 3 : 0, PaddingBottom = padded ? 4 : 0 } }] }] }] } });
    /// <summary>只读打开实际ZIP。</summary>
    private static ZipArchive Open(byte[] content) => new(new MemoryStream(content), ZipArchiveMode.Read);
    /// <summary>读取实际内容部件。</summary>
    private static XDocument Read(ZipArchive zip) { using Stream input = zip.GetEntry("content.xml")!.Open(); return XDocument.Load(input); }
}

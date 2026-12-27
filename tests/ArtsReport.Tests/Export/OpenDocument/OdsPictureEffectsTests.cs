using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>从正式ODS渲染产物验证原生灰度和图片透明度，不将像素重编码冒充可编辑效果。</summary>
public sealed class OdsPictureEffectsTests
{
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

    /// <summary>透明度转为100×(1-t)的图片不透明度，灰度是独立的原生颜色模式；端点不丢图片。</summary>
    /// <param name="gray">是否要求灰度。</param>
    /// <param name="transparency">布局原透明度，包含量化到端点的小值。</param>
    /// <param name="opacity">预期原生百分比。</param>
    [Theory]
    [InlineData(false, 0, "100%")][InlineData(true, 0, "100%")]
    [InlineData(false, .25, "75%")][InlineData(true, .25, "75%")]
    [InlineData(false, .5, "50%")][InlineData(true, .5, "50%")]
    [InlineData(false, 1, "0%")][InlineData(true, 1, "0%")]
    [InlineData(false, .12345678, "87.654322%")][InlineData(true, .75, "25%")]
    [InlineData(false, .000000001, "100%")][InlineData(true, .999999999, "0%")]
    public async Task NativeAppearanceKeepsImageAndSourceBytes(bool gray, double transparency, string opacity)
    {
        byte[] bytes = OdsImageData.Png(); PictureLayoutContent picture = Picture(bytes, gray, transparency);
        var result = await Export([Component(picture)]); using ZipArchive zip = Open(result.Content); XDocument content = Content(zip);
        XElement frame = Assert.Single(content.Descendants(Draw + "frame")); XElement properties = Properties(content, frame);
        // 默认值允许旧包未显式声明，构成真实旧行为对照；新实现仍需保证不同效果样式彼此隔离。
        Assert.Equal(gray ? "greyscale" : "standard", properties.Attribute(Draw + "color-mode")?.Value ?? "standard");
        Assert.Equal(opacity, properties.Attribute(Draw + "image-opacity")?.Value ?? "100%");
        Assert.Null(properties.Attribute(Draw + "opacity")); Assert.Single(frame.Elements(Draw + "image")); AssertBytes(zip, bytes);
        Assert.Equal(gray, picture.Grayscale); Assert.Equal(transparency, picture.Transparency); Assert.Equal(OdsImageData.Source(bytes), picture.Source);
    }

    /// <summary>图片灰度/透明度与原图毫米裁剪保存在同一个graphic定义，不改变裁剪或原图资源。</summary>
    [Fact]
    public async Task EffectsComposeWithNativeCrop()
    {
        byte[] bytes = OdsImageData.Png(); PictureLayoutContent picture = Picture(bytes, true, .25); picture.SizeMode = PictureSizeMode.Cover;
        picture.ImageAlign = PictureImageAlign.Center_Center;
        var result = await Export([Component(picture)]); using ZipArchive zip = Open(result.Content); XDocument content = Content(zip);
        XElement properties = Properties(content, content.Descendants(Draw + "frame").Single());
        Assert.Equal("rect(0mm, 7.5mm, 0mm, 7.5mm)", properties.Attribute(Fo + "clip")?.Value);
        Assert.Equal("greyscale", properties.Attribute(Draw + "color-mode")?.Value); Assert.Equal("75%", properties.Attribute(Draw + "image-opacity")?.Value);
        AssertBytes(zip, bytes);
    }

    /// <summary>原图含每像素alpha时仍保留原编码，整体图片opacity独立存在，不能用填色opacity代替。</summary>
    [Fact]
    public async Task PerPixelAlphaIsNotReencodedByNativeEffects()
    {
        byte[] bytes = OdsImageData.AlphaPng(); var result = await Export([Component(Picture(bytes, true, .5))]);
        using ZipArchive zip = Open(result.Content); XDocument content = Content(zip);
        AssertBytes(zip, bytes); Assert.Equal("50%", Properties(content, content.Descendants(Draw + "frame").Single()).Attribute(Draw + "image-opacity")?.Value);
    }

    /// <summary>资源可共用但颜色/透明度样式必须隔离；相同组合跨表按内容复用。</summary>
    [Fact]
    public async Task AppearanceVariantsReuseOnlyIdenticalGraphicStyles()
    {
        byte[] bytes = OdsImageData.Png(); ReportLayoutDocument layout = new();
        for (int page = 0; page < 2; page++) layout.Pages.Add(new() { Width = 100, Height = 100, Bands = [new() { Components = [
            Component(Picture(bytes, false, 0)), Component(Picture(bytes, true, 0)), Component(Picture(bytes, false, .5)), Component(Picture(bytes, true, .5))] }] });
        var result = await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = layout });
        using ZipArchive zip = Open(result.Content); XDocument content = Content(zip); var frames = content.Descendants(Draw + "frame").ToArray();
        string[] names = frames.Select(frame => frame.Attribute(Draw + "style-name")!.Value).ToArray();
        Assert.Equal(8, names.Length); Assert.Equal(4, names.Take(4).Distinct().Count()); Assert.Equal(names.Take(4), names.Skip(4));
        Assert.Equal(new[] { "standard", "greyscale", "standard", "greyscale" }, frames.Take(4).Select(frame => Properties(content, frame).Attribute(Draw + "color-mode")!.Value));
        Assert.Equal(new[] { "100%", "100%", "50%", "50%" }, frames.Take(4).Select(frame => Properties(content, frame).Attribute(Draw + "image-opacity")!.Value));
        AssertBytes(zip, bytes);
    }

    /// <summary>非有限或越界透明度必须显式失败，不能静默夹取到0/1后返回看似成功的图片。</summary>
    /// <param name="value">无效透明度。</param>
    [Theory]
    [InlineData(double.NaN)][InlineData(double.PositiveInfinity)][InlineData(double.NegativeInfinity)]
    [InlineData(-.001)][InlineData(1.001)][InlineData(double.MaxValue)][InlineData(double.MinValue)]
    public async Task InvalidTransparencyIsRejected(double value) => await Assert.ThrowsAsync<ReportRenderingException>(() => Export([Component(Picture(OdsImageData.Png(), false, value))]));

    /// <summary>法语小数逗号不能污染ODF图片百分比，也不能修改调用方原值。</summary>
    [Fact]
    public async Task ImageOpacityUsesInvariantDecimalPoint()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var result = await Export([Component(Picture(OdsImageData.Png(), false, .1234567))]); using ZipArchive zip = Open(result.Content); XDocument content = Content(zip);
            Assert.Equal("87.65433%", Properties(content, content.Descendants(Draw + "frame").Single()).Attribute(Draw + "image-opacity")?.Value);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>隐藏对象不参与效果校验，仍沿用现有可见叶节点遍历。</summary>
    [Fact]
    public async Task HiddenInvalidAppearanceDoesNotMaterialize()
    {
        byte[] bytes = OdsImageData.Png(); LayoutComponent hidden = Component(Picture(bytes, true, double.NaN)); hidden.IsVisible = false;
        var result = await Export([Component(Picture(bytes, false, 0)), hidden]); using ZipArchive zip = Open(result.Content);
        Assert.Single(Content(zip).Descendants(Draw + "frame")); AssertBytes(zip, bytes);
    }

    /// <summary>构造仅含图片数据和效果的准备内容。</summary>
    /// <param name="bytes">合成静态PNG。</param>
    /// <param name="gray">灰度标记。</param>
    /// <param name="transparency">整体透明度。</param>
    /// <returns>独立可检查的准备内容。</returns>
    private static PictureLayoutContent Picture(byte[] bytes, bool gray, double transparency) => new()
    { Source = OdsImageData.Source(bytes), SizeMode = PictureSizeMode.Stretch, Grayscale = gray, Transparency = transparency };

    /// <summary>为图片定义实际毫米范围。</summary>
    /// <param name="picture">准备图片内容。</param>
    /// <returns>可参与真实渲染的布局组件。</returns>
    private static LayoutComponent Component(PictureLayoutContent picture) => new() { Bounds = new(5, 6, 10, 20), Content = picture };

    /// <summary>调用正式默认ODS服务，不直接测试内部样式规划器。</summary>
    /// <param name="components">按源顺序排列的合成组件。</param>
    /// <returns>实际ODS产物。</returns>
    private static Task<RenderResult> Export(List<LayoutComponent> components) => ReportRenderServiceFactory.CreateDefault().RenderAsync(new()
    { Format = RenderFormat.Ods, LayoutDocument = new() { Pages = [new() { Width = 100, Height = 100, Bands = [new() { Components = components }] }] } });

    /// <summary>只读打开实际内存包。</summary>
    /// <param name="bytes">完整ODS字节。</param>
    /// <returns>拥有内存流的只读ZIP。</returns>
    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes), ZipArchiveMode.Read);

    /// <summary>读取真实内容部件，保持调用方包的所有权。</summary>
    /// <param name="zip">实际包。</param>
    /// <returns>解析的内容XML。</returns>
    private static XDocument Content(ZipArchive zip) { using Stream stream = zip.GetEntry("content.xml")!.Open(); return XDocument.Load(stream); }

    /// <summary>沿真实frame引用查找graphic属性，防止检查未被引用的样式。</summary>
    /// <param name="content">实际内容。</param>
    /// <param name="frame">待检查图片框。</param>
    /// <returns>实际生效的graphic属性。</returns>
    private static XElement Properties(XDocument content, XElement frame) => content.Descendants(Style + "style")
        .Single(style => style.Attribute(Style + "name")?.Value == frame.Attribute(Draw + "style-name")!.Value).Element(Style + "graphic-properties")!;

    /// <summary>逐字节验证原图唯一资源，灰度和alpha不能改写源编码。</summary>
    /// <param name="zip">实际包。</param>
    /// <param name="expected">原始合成字节。</param>
    private static void AssertBytes(ZipArchive zip, byte[] expected)
    {
        ZipArchiveEntry resource = Assert.Single(zip.Entries.Where(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)));
        using MemoryStream copy = new(); using (Stream input = resource.Open()) input.CopyTo(copy); Assert.Equal(expected, copy.ToArray());
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>核对原生ODS条码模块、说明文字及混合图层，不以条码值或栅格图片替代准备模块。</summary>
public sealed class OdsBarcodeTests
{
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0", Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0", Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

    /// <summary>一维相邻黑模块合并，保留前导和中间白区；值与编码种类不触发重新编码。</summary>
    [Fact]
    public async Task FrozenModulesBecomeNativeRectsWithoutRasterResources()
    {
        BarcodeLayoutContent barcode = Linear(); bool[] original = barcode.Modules.ToArray();
        var result = await Export([Component(barcode)]); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        XElement group = Assert.Single(content.Descendants(Draw + "g")); var bars = group.Elements(Draw + "rect").ToArray();
        Assert.Equal(2, bars.Length); Bounds(bars[0], 15, 6, 20, 20); Bounds(bars[1], 45, 6, 10, 20);
        Assert.Empty(content.Descendants(Draw + "image")); Assert.Empty(zip.Entries.Where(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal)));
        Assert.Equal(original, barcode.Modules); Assert.All(group.Elements(), element => Assert.Null(element.Attribute(Draw + "z-index")));
    }

    /// <summary>按最终相对权重计算宽度，不把宽白区压缩为普通模块。</summary>
    [Fact]
    public async Task WeightedModulesKeepActualPhysicalWidths()
    {
        BarcodeLayoutContent barcode = new() { Modules = [true, false, true], ModuleWidths = [1, 3, 2], Value = "冻结权重" };
        var result = await Export([Component(barcode)]); using ZipArchive zip = Open(result.Content); var bars = Read(zip).Descendants(Draw + "rect").ToArray();
        Assert.Equal(2, bars.Length); Bounds(bars[0], 5, 6, 10, 20); Bounds(bars[1], 45, 6, 20, 20);
        Assert.Equal(new[] {1d,3,2}, barcode.ModuleWidths);
    }

    /// <summary>说明区沿共享14pt物理契约，不把14当作毫米；隐藏说明不缩短模块。</summary>
    /// <param name="show">是否显示说明。</param>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task CaptionUsesSharedPhysicalHeight(bool show)
    {
        BarcodeLayoutContent barcode = Linear(); barcode.ShowText = show;
        var result = await Export([Component(barcode)]); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        double caption = show ? 14 * 25.4 / 72 : 0;
        Assert.All(content.Descendants(Draw + "rect"), bar => AssertClose(20-caption, bar.Attribute(Svg + "height")!.Value));
        var frames = content.Descendants(Draw + "text-box").Select(box => box.Parent!).ToArray(); Assert.Equal(show ? 1 : 0, frames.Length);
        if (show) { Bounds(frames[0], 5, 26-caption, 60, caption); Assert.Equal(barcode.Value, Plain(frames[0].Descendants(Text + "p").Single())); }
    }

    /// <summary>二维模块等比居中，ShowText不额外生成一维说明区。</summary>
    [Fact]
    public async Task MatrixModulesAreSquareAndCentered()
    {
        BarcodeLayoutContent barcode = new() { Kind = BarcodeKind.QrCode, Value = "矩阵", MatrixSize = 3, ShowText = true,
            Modules = [true,false,true,false,true,false,true,false,true] };
        var result = await Export([Component(barcode, new(5, 6, 60, 30))]); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        var bars = content.Descendants(Draw + "rect").ToArray(); Assert.Equal(5, bars.Length);
        Bounds(bars[0], 20, 6, 10, 10); Bounds(bars[1], 40, 6, 10, 10); Bounds(bars[2], 30, 16, 10, 10); Bounds(bars[4], 40, 26, 10, 10);
        Assert.Empty(content.Descendants(Draw + "text-box"));
    }

    /// <summary>没有模块时保留准备诊断文字，不能制造假的条纹或仅返回空白成功。</summary>
    [Fact]
    public async Task DiagnosticOnlyBarcodeKeepsLiteralText()
    {
        BarcodeLayoutContent barcode = new() { Value = "不应显示的原值", DiagnosticMessage = "条码诊断 <&>\n第二行", ShowText = true };
        var result = await Export([Component(barcode)]); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        Assert.Empty(content.Descendants(Draw + "rect")); XElement box = Assert.Single(content.Descendants(Draw + "text-box"));
        Assert.Equal(barcode.DiagnosticMessage, Plain(box.Element(Text + "p")!)); Bounds(box.Parent!, 5, 6, 60, 20);
    }

    /// <summary>极矮条码保持共享说明区裁剪语义，不产生负高或虚构的黑条。</summary>
    /// <param name="height">小于14pt的毫米高度。</param>
    [Theory]
    [InlineData(1)][InlineData(4)]
    public async Task ShortCaptionDoesNotCreateNegativeBars(double height)
    {
        BarcodeLayoutContent barcode = Linear(); barcode.ShowText = true;
        var result = await Export([Component(barcode, new(5, 6, 60, height))]); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        Assert.Empty(content.Descendants(Draw + "rect")); Bounds(content.Descendants(Draw + "text-box").Single().Parent!, 5, 6, 60, height);
    }

    /// <summary>说明文字保留空白与Unicode，字体和色彩继承组件，文字框固定且超出裁剪。</summary>
    [Fact]
    public async Task CaptionPreservesWhitespaceAndResolvedTypography()
    {
        BarcodeLayoutContent barcode = Linear(); barcode.ShowText = true; barcode.Value = "=1+2  汉\t😀\n<&>";
        LayoutComponent component = Component(barcode); component.Foreground = "#123456"; component.FontFamily = "Arial"; component.FontSize = 12; component.Bold = true; component.Italic = true;
        var result = await Export([component]); using ZipArchive zip = Open(result.Content); XDocument content = Read(zip);
        XElement frame = content.Descendants(Draw + "text-box").Single().Parent!; Assert.Equal(barcode.Value, Plain(frame.Descendants(Text + "p").Single()));
        XElement style = StyleFor(content, frame); XElement font = style.Element(Style + "text-properties")!;
        Assert.Equal("Arial", font.Attribute(Fo + "font-family")?.Value); Assert.Equal("12pt", font.Attribute(Fo + "font-size")?.Value);
        Assert.Equal("bold", font.Attribute(Fo + "font-weight")?.Value); Assert.Equal("italic", font.Attribute(Fo + "font-style")?.Value);
        Assert.Equal("#123456", font.Attribute(Fo + "color")?.Value);
        Assert.Equal("clip", style.Element(Style + "graphic-properties")?.Attribute(Style + "overflow-behavior")?.Value);
        Assert.All(content.Descendants(Draw + "rect"), bar => Assert.Equal("#123456", StyleFor(content, bar).Element(Style + "graphic-properties")?.Attribute(Draw + "fill-color")?.Value));
    }

    /// <summary>图片和条码共享同一源顺序，条码群组内部不额外写违反ODF的z-index。</summary>
    [Fact]
    public async Task PicturesAndBarcodesKeepOneDrawingOrder()
    {
        LayoutComponent image = new() { Bounds = new(5, 6, 60, 20), Content = new PictureLayoutContent { Source = OdsImageData.Source(OdsImageData.Png()), SizeMode = PictureSizeMode.Stretch } };
        var result = await Export([image, Component(Linear()), image, Component(Linear())]); using ZipArchive zip = Open(result.Content);
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XElement shapes = Read(zip).Descendants(table + "shapes").Single();
        Assert.Equal(new[] {"frame","g","frame","g"}, shapes.Elements().Select(element => element.Name.LocalName));
        Assert.Equal(new[] {"0","1","2","3"}, shapes.Elements().Select(element => element.Attribute(Draw + "z-index")!.Value));
        Assert.All(shapes.Elements(Draw + "g").Elements(), element => Assert.Null(element.Attribute(Draw + "z-index")));
    }

    /// <summary>后置原生文字尚不能盖在条码绘图之上时必须明确拒绝。</summary>
    [Fact]
    public async Task LaterOverlappingNativeCellIsRejected() => await Assert.ThrowsAsync<ReportRenderingException>(() =>
        Export([Component(Linear()), new() { Bounds = new(5, 6, 60, 20), Content = new TextLayoutContent { Text = "前景文字" } }]));

    /// <summary>容器绝对偏移仍一致，隐藏坏条码不进入规划。</summary>
    [Fact]
    public async Task ContainerOffsetsAndVisibilityArePreserved()
    {
        LayoutComponent hidden = Component(new() { MatrixSize = 3, Modules = [true] }); hidden.IsVisible = false;
        var result = await Export([new() { Bounds = new(10, 20, 80, 40), Content = new ContainerLayoutContent { Components = [Component(Linear()), hidden] } }]);
        using ZipArchive zip = Open(result.Content); var bars = Read(zip).Descendants(Draw + "rect").ToArray(); Assert.Equal(2, bars.Length); Bounds(bars[0], 25, 26, 20, 20);
    }

    /// <summary>新增好友沿既有机制复用内部几何，保留原PDF与测试授权，不创建新公开几何API。</summary>
    [Fact]
    public void CommonGeometryHasExcelFriendAndKeepsExistingFriends()
    {
        var assembly = typeof(BarcodePngEncoder).Assembly;
        string[] friends = assembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), false).Cast<InternalsVisibleToAttribute>().Select(value => value.AssemblyName).ToArray();
        Assert.Contains("ArtsReport.Export.Excel", friends); Assert.Contains("ArtsReport.Export.Pdf", friends); Assert.Contains("ArtsReport.Tests", friends);
        Assert.False(assembly.GetType("ArtsReport.Export.Common.BarcodeDrawingGeometry")!.IsPublic);
    }

    /// <summary>畸形模块、无法表达的物理精度和未支持装饰/透明色彩均明确失败。</summary>
    /// <param name="variant">本项无效或尚未支持的场景。</param>
    [Theory]
    [InlineData("matrix-negative")][InlineData("matrix-mismatch")][InlineData("matrix-weights")][InlineData("weight-count")]
    [InlineData("weight-zero")][InlineData("weight-nan")][InlineData("weight-inf")][InlineData("weight-tiny")][InlineData("weight-huge")]
    [InlineData("physical-tiny")][InlineData("negative-x")][InlineData("zero-width")][InlineData("negative-height")]
    [InlineData("alpha")][InlineData("bad-color")][InlineData("background")][InlineData("border")]
    public async Task InvalidOrUnimplementedBarcodeInputsAreRejected(string variant)
    {
        BarcodeLayoutContent barcode = new() { Modules = [true, false, true] }; LayoutComponent component = Component(barcode);
        switch (variant)
        {
            case "matrix-negative": barcode.MatrixSize = -1; break;
            case "matrix-mismatch": barcode.MatrixSize = 2; break;
            case "matrix-weights": barcode.MatrixSize = 2; barcode.Modules = [true,false,false,true]; barcode.ModuleWidths = [1,1,1,1]; break;
            case "weight-count": barcode.ModuleWidths = [1]; break;
            case "weight-zero": barcode.ModuleWidths = [1,0,1]; break;
            case "weight-nan": barcode.ModuleWidths = [1,double.NaN,1]; break;
            case "weight-inf": barcode.ModuleWidths = [1,double.PositiveInfinity,1]; break;
            case "weight-tiny": barcode.ModuleWidths = [1,1e-12,1]; break;
            case "weight-huge": barcode.ModuleWidths = [1,2e6,1]; break;
            case "physical-tiny": barcode.ModuleWidths = [1e-6,1e6,1e-6]; break;
            case "negative-x": component.Bounds = new(-1,6,60,20); break;
            case "zero-width": component.Bounds = new(5,6,0,20); break;
            case "negative-height": component.Bounds = new(5,6,60,-1); break;
            case "alpha": component.Foreground = "#80000000"; break;
            case "bad-color": component.Foreground = "invalid-color"; break;
            case "background": component.Background = "invalid-background"; break;
            case "border": component.BorderLines = ReportBorderLines.All; component.BorderColor = "invalid-border"; break;
        }
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component]));
    }

    /// <summary>提供冻结的一维模块；Kind/Value不用于本阶段重新编码。</summary>
    private static BarcodeLayoutContent Linear() => new() { Kind = BarcodeKind.Code128, Value = "冻结ABC", Modules = [false,true,true,false,true,false] };
    /// <summary>创建物理范围明确的条码组件。</summary>
    private static LayoutComponent Component(BarcodeLayoutContent barcode, LayoutRectangle? bounds = null) => new() { Bounds = bounds ?? new(5,6,60,20), Content = barcode };
    /// <summary>经正式默认服务产生ODS。</summary>
    private static Task<RenderResult> Export(List<LayoutComponent> components) => ReportRenderServiceFactory.CreateDefault().RenderAsync(new()
    { Format = RenderFormat.Ods, LayoutDocument = new() { Pages = [new() { Width = 150, Height = 150, Bands = [new() { Components = components }] }] } });
    /// <summary>只读打开实际包。</summary>
    private static ZipArchive Open(byte[] content) => new(new MemoryStream(content), ZipArchiveMode.Read);
    /// <summary>读取内容部件。</summary>
    private static XDocument Read(ZipArchive zip) { using Stream input = zip.GetEntry("content.xml")!.Open(); return XDocument.Load(input); }
    /// <summary>沿元素实际引用读取图形样式。</summary>
    private static XElement StyleFor(XDocument content, XElement element) => content.Descendants(Style + "style").Single(style => style.Attribute(Style + "name")?.Value == element.Attribute(Draw + "style-name")!.Value);
    /// <summary>检查全部毫米坐标，不把像素值当毫米。</summary>
    private static void Bounds(XElement element, double x, double y, double width, double height)
    { AssertClose(x, element.Attribute(Svg + "x")!.Value); AssertClose(y, element.Attribute(Svg + "y")!.Value); AssertClose(width, element.Attribute(Svg + "width")!.Value); AssertClose(height, element.Attribute(Svg + "height")!.Value); }
    /// <summary>允许现有ODF六位小数毫米的舍入误差。</summary>
    private static void AssertClose(double value, string actual) { Assert.EndsWith("mm", actual); Assert.InRange(Math.Abs(value-double.Parse(actual[..^2], CultureInfo.InvariantCulture)), 0, .000001); }
    /// <summary>独立还原ODF空白节点，验证条码说明原文。</summary>
    private static string Plain(XElement element) => string.Concat(element.Nodes().Select(node => node is XText text ? text.Value : node is XElement child
        ? child.Name == Text + "s" ? new string(' ', int.Parse(child.Attribute(Text + "c")?.Value ?? "1", CultureInfo.InvariantCulture))
            : child.Name == Text + "tab" ? "\t" : child.Name == Text + "line-break" ? "\n" : Plain(child) : string.Empty));
}

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Barcodes;

/// <summary>从正式SVG解析真实模块矩形，逐一验证准备结果；不以存在SVG签名或条码值作为成功证据。</summary>
public sealed class BarcodeSvgTests
{
    private static readonly XNamespace S = "http://www.w3.org/2000/svg";

    /// <summary>四种现有编码的矢量覆盖必须与准备模块一致，条码说明显式控制，二维码保持正方形居中。</summary>
    [Theory]
    [InlineData(BarcodeKind.Code128, false)] [InlineData(BarcodeKind.Code128, true)]
    [InlineData(BarcodeKind.Code39, false)] [InlineData(BarcodeKind.Code39, true)]
    [InlineData(BarcodeKind.Ean13, false)] [InlineData(BarcodeKind.Ean13, true)]
    [InlineData(BarcodeKind.QrCode, false)] [InlineData(BarcodeKind.QrCode, true)]
    public async Task PreparedModulesBecomeRealVectorRectangles(BarcodeKind kind, bool showText)
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"name\":\"P\"}]}");
        report.Document.Pages[0].Bands.Add(new() { Kind = ReportBandKind.ReportTitle, Height = 60,
            Components = [new BarcodeObject { Name = "Code", Kind = kind, Value = kind == BarcodeKind.Ean13 ? "6901234567892" : "HIS-20261028",
                Width = 60, Height = 50, ShowText = showText, Foreground = "#AA0022" }] });
        await report.PrepareAsync(); var component = report.PreparedPages!.Pages[0].Bands[0].Components[0];
        var barcode = Assert.IsType<BarcodeLayoutContent>(component.Content); Assert.Null(barcode.DiagnosticMessage);
        XElement root = XElement.Parse(Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Svg)).Content));
        XElement fragment = Assert.Single(root.Descendants(S + "svg").Where(element => (string?)element.Attribute("class") == "barcode-vector"));
        Assert.Equal("hidden", (string?)fragment.Attribute("overflow")); Assert.Empty(fragment.Descendants(S + "image"));
        XElement[] rectangles = fragment.Descendants(S + "rect").Where(element => (string?)element.Attribute("class") == "barcode-module").ToArray();
        Assert.NotEmpty(rectangles); Assert.All(rectangles, rect => Assert.Equal("#AA0022", (string?)rect.Attribute("fill")));
        double width = Number(fragment, "width"), height = Number(fragment, "height");
        double caption = kind != BarcodeKind.QrCode && showText ? 14d * 96 / 72 : 0;
        foreach (XElement rect in rectangles)
        {
            Assert.True(Number(rect, "width") > 0 && Number(rect, "height") > 0);
            Assert.InRange(Number(rect, "x"), 0, width); Assert.InRange(Number(rect, "y"), 0, height);
            Assert.True(Number(rect, "x") + Number(rect, "width") <= width + 1e-8);
            Assert.True(Number(rect, "y") + Number(rect, "height") <= height - caption + 1e-8);
        }
        for (int index = 0; index < barcode.Modules.Count; index++)
        {
            double size = barcode.MatrixSize > 0 ? Math.Min(width, height) / barcode.MatrixSize : width / barcode.Modules.Count;
            double x = barcode.MatrixSize > 0 ? (width - size * barcode.MatrixSize) / 2 + (index % barcode.MatrixSize + .5) * size : (index + .5) * size;
            double y = barcode.MatrixSize > 0 ? (height - size * barcode.MatrixSize) / 2 + (index / barcode.MatrixSize + .5) * size : (height - caption) / 2;
            Assert.Equal(barcode.Modules[index], rectangles.Any(rect => Contains(rect, x, y)));
        }
        var text = fragment.Descendants(S + "text").ToArray();
        if (showText && kind != BarcodeKind.QrCode) Assert.Equal(barcode.Value, Assert.Single(text).Value);
        else Assert.Empty(text);
    }

    private static bool Contains(XElement rect, double x, double y) => x > Number(rect, "x") && x < Number(rect, "x") + Number(rect, "width")
        && y > Number(rect, "y") && y < Number(rect, "y") + Number(rect, "height");
    private static double Number(XElement element, string attribute) => double.Parse(element.Attribute(attribute)!.Value, CultureInfo.InvariantCulture);

    /// <summary>说明为最终文字而非模板表达式或HTML，保留样式且局部裁剪，不改变原模块。</summary>
    [Fact]
    public async Task CaptionEscapesFinalTextAndPreservesStyle()
    {
        const string value = "[Items.Code] <script> & \"checked\"";
        var barcode = new BarcodeLayoutContent { Modules = [true, true, false, true], Value = value, ShowText = true };
        var component = Component(barcode); component.FontFamily = "Arial\" onclick=\"bad"; component.Bold = true; component.Italic = true;
        var root = await Export(component);
        var fragment = Fragment(root); var caption = Assert.Single(fragment.Descendants(S + "svg"));
        var text = Assert.Single(caption.Elements(S + "text"));
        Assert.Equal(value, text.Value); Assert.Equal(value, fragment.Element(S + "title")!.Value);
        Assert.Equal("middle", (string?)text.Attribute("text-anchor")); Assert.Equal(component.FontFamily, (string?)text.Attribute("font-family"));
        Assert.Equal("bold", (string?)text.Attribute("font-weight")); Assert.Equal("italic", (string?)text.Attribute("font-style"));
        Assert.Equal("preserve", (string?)text.Attribute(XNamespace.Xml + "space"));
        Assert.Empty(root.Descendants(S + "script")); Assert.Empty(root.Descendants().Attributes("onclick"));
        Assert.Equal(14d * 96 / 72, Number(caption, "height"), 8);
        Assert.Equal(Number(fragment, "height"), Number(caption, "y") + Number(caption, "height"), 8);
        Assert.Equal("hidden", (string?)caption.Attribute("overflow")); Assert.Equal(value, barcode.Value);
        Assert.Equal(new[] { true, true, false, true }, barcode.Modules); Assert.Same(barcode, component.Content);
    }

    /// <summary>跨页坐标使用本地视口，多个条码不共享裁剪ID，隐藏对象不输出。</summary>
    [Fact]
    public async Task PagesKeepIndependentLocalViewports()
    {
        var first = Component(new() { Modules = [true, false, true], ShowText = true, Value = "A" });
        var second = Component(new() { Modules = [false, true, false], ShowText = true, Value = "B" }); second.Bounds = new(30, 8, 40, 12);
        var hidden = Component(new() { Modules = [true], Value = "HIDDEN" }); hidden.IsVisible = false;
        var layout = new ReportLayoutDocument { Pages = [Page(first, second, hidden), Page(first, second)] };
        var root = XElement.Parse(Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content));
        Assert.Equal(4, root.Descendants(S + "svg").Count(element => (string?)element.Attribute("class") == "barcode-vector"));
        Assert.DoesNotContain("HIDDEN", root.ToString()); Assert.Empty(root.Descendants().Attributes("id"));
        XElement[] groups = root.Elements(S + "g").ToArray(); Assert.Equal(2, groups.Length);
        Assert.NotEqual((string?)groups[0].Attribute("transform"), (string?)groups[1].Attribute("transform"));
        foreach (var group in groups)
        {
            var fragments = group.Elements(S + "svg").ToArray(); Assert.Equal(2, fragments.Length);
            Assert.Equal(30 * 96d / 25.4, Number(fragments[1], "x"), 8); Assert.Equal(8 * 96d / 25.4, Number(fragments[1], "y"), 8);
            Assert.Equal(new[] { "A", "B" }, fragments.Select(element => element.Element(S + "title")!.Value));
        }
    }

    /// <summary>无法编码时输出明确诊断而非虚假模块；极矮视口不生成负高度条码。</summary>
    [Fact]
    public async Task DiagnosticAndTinyCaptionRemainClipped()
    {
        var empty = Component(new() { Value = "NOT-A-BARCODE", DiagnosticMessage = "非法 <字符>", ShowText = false });
        var fragment = Fragment(await Export(empty)); Assert.Empty(fragment.Descendants(S + "rect"));
        Assert.Equal("非法 <字符>", Assert.Single(fragment.Elements(S + "text")).Value);
        var tiny = Component(new() { Modules = [true, false, true], Value = "X", ShowText = true }); tiny.Bounds = new(2, 2, 10, 1);
        fragment = Fragment(await Export(tiny)); Assert.Empty(fragment.Descendants(S + "rect"));
        var caption = Assert.Single(fragment.Elements(S + "svg")); Assert.Equal(0, Number(caption, "y"));
        Assert.Equal(Number(fragment, "height"), Number(caption, "height"));
        tiny.Bounds = tiny.Bounds with { Height = 0 }; Assert.Empty((await Export(tiny)).Descendants(S + "svg"));
    }

    /// <summary>SVG与PNG/PDF一样拒绝不完整/负数/极大矩阵，不能读取越界或静默画出另一种条码。</summary>
    [Theory]
    [InlineData(-1)] [InlineData(2)] [InlineData(int.MaxValue)]
    public async Task InvalidMatrixReportsRenderingError(int size)
        => await Assert.ThrowsAsync<ReportRenderingException>(() => Export(Component(new() { Modules = [true], MatrixSize = size })));

    /// <summary>模块不能用常规三位小数舍入为零宽，白缝也不能被额外加宽的黑条覆盖。</summary>
    [Fact]
    public async Task VeryNarrowModulesRetainDoublePrecision()
    {
        var barcode = new BarcodeLayoutContent { Modules = Enumerable.Range(0, 1001).Select(index => index % 2 == 0).ToList() };
        var component = Component(barcode); component.Bounds = new(0, 0, .0001, 1);
        var fragment = Fragment(await Export(component)); var rectangles = fragment.Elements(S + "rect").ToArray();
        Assert.Equal(501, rectangles.Length); double moduleWidth = Number(fragment, "width") / 1001;
        Assert.All(rectangles, rect => Assert.True(Number(rect, "width") > 0));
        for (int index = 0; index < 1001; index++) Assert.Equal(barcode.Modules[index], rectangles.Any(rect => Contains(rect, (index + .5) * moduleWidth, .5)));
    }

    /// <summary>非法位置或尺寸不能把NaN/Infinity写到看似成功的SVG中。</summary>
    [Theory]
    [InlineData(double.NaN, 1)] [InlineData(double.PositiveInfinity, 1)]
    [InlineData(1, double.NaN)] [InlineData(1, double.PositiveInfinity)]
    public async Task NonFiniteViewportIsRejected(double x, double width)
    {
        var component = Component(new() { Modules = [true, false] }); component.Bounds = new(x, 0, width, 10);
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export(component));
    }

    private static LayoutComponent Component(BarcodeLayoutContent barcode) => new() { Bounds = new(5, 5, 40, 20), FontSize = 10,
        FontFamily = "Arial", Foreground = "#123456", Content = barcode };
    private static ReportLayoutPage Page(params LayoutComponent[] components) => new() { Width = 100, Height = 80, Bands = [new() { Components = components.ToList() }] };
    private static XElement Fragment(XElement root) => Assert.Single(root.Descendants(S + "svg").Where(element => (string?)element.Attribute("class") == "barcode-vector"));
    private static async Task<XElement> Export(LayoutComponent component) => XElement.Parse(Encoding.UTF8.GetString((await new SvgReportExporter()
        .RenderAsync(new() { LayoutDocument = new() { Pages = [Page(component)] } })).Content));
}

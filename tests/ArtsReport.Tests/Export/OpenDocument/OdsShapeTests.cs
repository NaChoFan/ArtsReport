using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>检查实际ODS包中的原生形状、物理笔画、独立透明度和保守图层占用。</summary>
public sealed class OdsShapeTests
{
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    /// <summary>五种已有几何使用可编辑原生元素，不生成图片或额外业务格。</summary>
    /// <param name="kind">现有模型形状。</param>
    /// <param name="element">对应ODF元素。</param>
    /// <param name="points">多边形的归一化顶点。</param>
    [Theory]
    [InlineData(ShapeKind.Rectangle, "rect", null)]
    [InlineData(ShapeKind.RoundedRectangle, "rect", null)]
    [InlineData(ShapeKind.Ellipse, "ellipse", null)]
    [InlineData(ShapeKind.Triangle, "polygon", "500,0 1000,1000 0,1000")]
    [InlineData(ShapeKind.Diamond, "polygon", "500,0 1000,500 500,1000 0,500")]
    public async Task ExistingKindsKeepNativeGeometry(ShapeKind kind, string element, string? points)
    {
        var result = await Export([Component(kind)]); XElement group = result.Descendants(Draw + "g").Single();
        XElement shape = Assert.Single(group.Elements()); Assert.Equal(Draw + element, shape.Name);
        Assert.Equal(new[] { "5mm", "6mm", "40mm", "20mm" }, new[] { "x", "y", "width", "height" }.Select(key => shape.Attribute(Svg + key)?.Value));
        Assert.Equal(points, shape.Attribute(Draw + "points")?.Value);
        Assert.Equal(points is null ? null : "0 0 1000 1000", shape.Attribute(Svg + "viewBox")?.Value);
        Assert.Empty(result.Descendants(Draw + "image")); Assert.Null(shape.Attribute(Draw + "z-index"));
        Assert.Equal("false", group.Attribute(Table + "table-background")?.Value);
    }

    /// <summary>填色与描边分别表达六档alpha，零透明度也保留原RGB。</summary>
    /// <param name="alpha">填色alpha字节，描边取互补值。</param>
    [Theory][InlineData(0)][InlineData(1)][InlineData(127)][InlineData(128)][InlineData(254)][InlineData(255)]
    public async Task FillAndStrokeKeepIndependentOpacity(int alpha)
    {
        LayoutComponent component = Component(); var shape = (ShapeLayoutContent)component.Content!;
        shape.FillColor = $"#{alpha:X2}123456"; shape.StrokeColor = $"#{255 - alpha:X2}ABCDEF";
        XDocument xml = await Export([component]); XElement props = Props(xml, xml.Descendants(Draw + "rect").Single());
        Assert.Equal("#123456", props.Attribute(Draw + "fill-color")?.Value); Percent(alpha, props.Attribute(Draw + "opacity")!.Value);
        Assert.Equal("#ABCDEF", props.Attribute(Svg + "stroke-color")?.Value); Percent(255 - alpha, props.Attribute(Svg + "stroke-opacity")!.Value);
    }

    /// <summary>形状专用线宽是磅，有限的非正值沿现有PNG/PDF规则夹至0.1磅。</summary>
    /// <param name="width">输入磅值。</param>
    /// <param name="expected">规范后的磅值。</param>
    [Theory][InlineData(-1, .1)][InlineData(0, .1)][InlineData(.01, .1)][InlineData(1, 1)][InlineData(2, 2)]
    public async Task DedicatedStrokeWidthUsesPoints(double width, double expected)
    {
        LayoutComponent component = Component(); ((ShapeLayoutContent)component.Content!).StrokeWidth = width;
        XDocument xml = await Export([component]); XElement props = Props(xml, xml.Descendants(Draw + "rect").Single());
        Assert.Equal(expected.ToString("0.######", CultureInfo.InvariantCulture) + "pt", props.Attribute(Svg + "stroke-width")?.Value);
        Assert.Equal("miter", props.Attribute(Draw + "stroke-linejoin")?.Value); Assert.Equal("butt", props.Attribute(Svg + "stroke-linecap")?.Value);
    }

    /// <summary>圆角沿统一6像素物理半径，细长与矮宽框都以短边夹取圆形半径。</summary>
    /// <param name="width">毫米宽。</param><param name="height">毫米高。</param><param name="radius">独立计算的毫米半径。</param>
    [Theory][InlineData(40, 20, 1.5875)][InlineData(1, 20, .5)][InlineData(2, 2, 1)][InlineData(40, 2, 1)]
    public async Task RoundedRadiusUsesPhysicalShortSide(double width, double height, double radius)
    {
        LayoutComponent component = Component(ShapeKind.RoundedRectangle); component.Bounds = new(5, 6, width, height);
        XElement rect = (await Export([component])).Descendants(Draw + "rect").Single();
        Assert.Equal(radius.ToString("0.######", CultureInfo.InvariantCulture) + "mm", rect.Attribute(Draw + "corner-radius")?.Value);
    }

    /// <summary>未设置填色时不填充，普通底色仍是组件矩形，所选边框最后绘制且使用像素线宽。</summary>
    [Fact]
    public async Task BackgroundAndComponentBordersStaySeparateFromShape()
    {
        LayoutComponent component = Component(ShapeKind.Ellipse); ((ShapeLayoutContent)component.Content!).FillColor = null;
        component.Background = "#80112233"; component.BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom; component.BorderColor = "#40445566"; component.BorderWidth = 2;
        XDocument xml = await Export([component]); XElement[] nodes = xml.Descendants(Draw + "g").Single().Elements().ToArray();
        Assert.Equal(new[] { "rect", "ellipse", "line", "line" }, nodes.Select(e => e.Name.LocalName));
        Assert.Equal("none", Props(xml, nodes[1]).Attribute(Draw + "fill")?.Value);
        Assert.Equal("#112233", Props(xml, nodes[0]).Attribute(Draw + "fill-color")?.Value); Percent(128, Props(xml, nodes[0]).Attribute(Draw + "opacity")!.Value);
        foreach (XElement line in nodes.Skip(2))
        {
            XElement props = Props(xml, line); Assert.Equal("#445566", props.Attribute(Svg + "stroke-color")?.Value);
            Percent(64, props.Attribute(Svg + "stroke-opacity")!.Value); Assert.Equal("0.529167mm", props.Attribute(Svg + "stroke-width")?.Value);
        }
    }

    /// <summary>混合图层严格按源顺序，容器偏移生效，隐藏非法形状不参与导出。</summary>
    [Fact]
    public async Task MixedLayersAndContainersKeepSourceOrder()
    {
        LayoutComponent hidden = Component((ShapeKind)999); hidden.IsVisible = false;
        XDocument xml = await Export([new LayoutComponent { Bounds = new(10, 20, 100, 100), Content = new ContainerLayoutContent { Components = [
            new() { Bounds = new(0, 0, 20, 5), Content = new TextLayoutContent { Text = "先置原生文字" } },
            Component(), new() { Bounds = new(5, 6, 40, 20), Content = new BarcodeLayoutContent { Modules = [true, false, true], ShowText = false } },
            Component(ShapeKind.Ellipse), hidden] } }]);
        XElement[] groups = xml.Descendants(Table + "shapes").Single().Elements().ToArray();
        Assert.Equal(new[] { "0", "1", "2" }, groups.Select(e => e.Attribute(Draw + "z-index")?.Value));
        Assert.Equal(new[] { "rect", "rect", "ellipse" }, groups.Select(e => e.Elements().First(n => n.Name.Namespace == Draw).Name.LocalName));
        Assert.Equal("15mm", groups[0].Element(Draw + "rect")?.Attribute(Svg + "x")?.Value); Assert.Contains("先置原生文字", xml.ToString());
    }

    /// <summary>跨表相同形状外观共用样式，形状种类和位置不污染外观键。</summary>
    [Fact]
    public async Task MatchingStylesAreSharedAcrossWorksheets()
    {
        XDocument xml = await Export([Component()], [Component(ShapeKind.Ellipse)]);
        Assert.Equal(2, xml.Descendants(Table + "table").Count());
        Assert.Single(xml.Descendants(Draw + "g").SelectMany(g => g.Elements()).Select(e => e.Attribute(Draw + "style-name")!.Value).Distinct());
    }

    /// <summary>描边向外的半宽属于占用，零alpha保留节点但不制造可见墨迹。</summary>
    /// <param name="alpha">零值是对照，其余一字节透明度仍可见。</param>
    [Theory][InlineData(0)][InlineData(1)]
    public async Task OutwardInkParticipatesInLaterCellOverlap(int alpha)
    {
        LayoutComponent component = Component(); var shape = (ShapeLayoutContent)component.Content!; shape.StrokeWidth = 4; shape.StrokeColor = $"#{alpha:X2}123456";
        LayoutComponent text = new() { Bounds = new(45.25, 6, 10, 20), Content = new TextLayoutContent { Text = "后置原生格" } };
        if (alpha == 0) Assert.Contains("后置原生格", (await Export([component, text])).ToString());
        else Assert.Contains("绘图之后存在重叠", (await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component, text]))).Message);
    }

    /// <summary>尖角粗笔画的保守占用覆盖理想miter，不只使用包围框半宽。</summary>
    /// <param name="kind">带尖角的现有多边形。</param>
    [Theory][InlineData(ShapeKind.Triangle)][InlineData(ShapeKind.Diamond)]
    public async Task PolygonMiterCannotCoverLaterNativeTextSilently(ShapeKind kind)
    {
        LayoutComponent component = Component(kind); component.Bounds = new(5, 30, 2, 20); ((ShapeLayoutContent)component.Content!).StrokeWidth = 4;
        LayoutComponent text = new() { Bounds = new(5, 27, 2, 1), Content = new TextLayoutContent { Text = "尖角外原生格" } };
        Assert.Contains("绘图之后存在重叠", (await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component, text]))).Message);
    }

    /// <summary>非法枚举、颜色、非有限尺寸/线宽和精度不足不能静默变成矩形或零宽线。</summary>
    /// <param name="variant">无效字段。</param>
    [Theory][InlineData("kind")][InlineData("nan")][InlineData("infinity")][InlineData("fill")][InlineData("stroke")]
    [InlineData("background")][InlineData("named")][InlineData("left")][InlineData("tiny")][InlineData("overflow")][InlineData("border")]
    public async Task InvalidShapesFailExplicitly(string variant)
    {
        LayoutComponent component = Component(); var shape = (ShapeLayoutContent)component.Content!;
        switch (variant)
        {
            case "kind": shape.Kind = (ShapeKind)999; break;
            case "nan": shape.StrokeWidth = double.NaN; break;
            case "infinity": shape.StrokeWidth = double.PositiveInfinity; break;
            case "fill": shape.FillColor = "invalid"; break;
            case "stroke": shape.StrokeColor = ""; break;
            case "background": component.Background = "invalid"; break;
            case "named": shape.FillColor = "Blue"; break;
            case "left": component.Bounds = new(-1, 6, 40, 20); break;
            case "tiny": component.Bounds = new(5, 6, 1e-8, 20); break;
            case "overflow": shape.Kind = ShapeKind.Triangle; shape.StrokeWidth = double.MaxValue; component.Bounds = new(5, 6, 2, 20); break;
            case "border": component.BorderLines = (ReportBorderLines)16; break;
        }
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component]));
    }

    /// <summary>正式门面复用准备快照，失败时不向目标流写入残缺包。</summary>
    /// <param name="valid">有效或无效填色。</param>
    [Theory][InlineData(true)][InlineData(false)]
    public async Task PreparedFacadeKeepsSnapshotAndAtomicStream(bool valid)
    {
        using Report report = new(); await report.LoadContentAsync($$"""
            {"pages":[{"bands":[{"kind":"ReportTitle","height":30,"components":[{"$type":"shape","name":"Shape","left":5,"top":6,"width":40,"height":20,"kind":"RoundedRectangle","fillColor":"{{(valid ? "#80123456" : "invalid")}}","strokeWidth":2}]}]}]}
            """, "shape.json");
        await report.PrepareAsync(); var snapshot = report.PreparedPages; using MemoryStream stream = new();
        if (valid) { await report.ExportAsync(RenderFormat.Ods, stream); Assert.Single(Read(stream.ToArray()).Descendants(Draw + "rect")); }
        else { await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, stream)); Assert.Equal(0, stream.Length); }
        Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>创建不带普通装饰的冻结形状。</summary>
    private static LayoutComponent Component(ShapeKind kind = ShapeKind.Rectangle) => new() { Bounds = new(5, 6, 40, 20), Content = new ShapeLayoutContent { Kind = kind, FillColor = "#123456", StrokeColor = "#ABCDEF", StrokeWidth = 1 } };
    /// <summary>每组组件输出一张工作表，走默认正式渲染服务。</summary>
    private static async Task<XDocument> Export(params LayoutComponent[][] sheets)
    {
        ReportLayoutDocument layout = new(); foreach (var components in sheets) layout.Pages.Add(new() { Width = 180, Height = 160, Bands = [new() { Components = components.ToList() }] });
        return Read((await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = layout })).Content);
    }
    /// <summary>读取实际ZIP内容部件。</summary>
    private static XDocument Read(byte[] bytes) { using ZipArchive zip = new(new MemoryStream(bytes), ZipArchiveMode.Read); using Stream stream = zip.GetEntry("content.xml")!.Open(); return XDocument.Load(stream); }
    /// <summary>沿元素引用读取已写出的图形样式。</summary>
    private static XElement Props(XDocument xml, XElement element) => xml.Descendants(Style + "style").Single(e => e.Attribute(Style + "name")!.Value == element.Attribute(Draw + "style-name")!.Value).Element(Style + "graphic-properties")!;
    /// <summary>独立按字节换算百分比，允许六位输出舍入。</summary>
    private static void Percent(int alpha, string actual) => Assert.InRange(Math.Abs(double.Parse(actual[..^1], CultureInfo.InvariantCulture) - alpha / 255d * 100), 0, .000001);
}

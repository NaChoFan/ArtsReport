using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>核对真实ODS的共享直线端点、任意规范虚线、端点装饰与独立笔画墨迹。</summary>
public sealed class OdsLineTests
{
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    /// <summary>对角/反向和非对角长边规则均委托共享端点，包括零宽、零高及点状组件。</summary>
    /// <param name="width">毫米宽。</param><param name="height">毫米高。</param><param name="diagonal">是否对角。</param><param name="reverse">是否反向。</param>
    /// <param name="x1">期望起点横偏移。</param><param name="y1">期望起点纵偏移。</param><param name="x2">期望终点横偏移。</param><param name="y2">期望终点纵偏移。</param>
    [Theory]
    [InlineData(40, 20, true, false, 0, 0, 40, 20)][InlineData(40, 20, true, true, 0, 20, 40, 0)]
    [InlineData(40, 20, false, true, 0, 0, 40, 0)][InlineData(20, 40, false, false, 0, 0, 0, 40)]
    [InlineData(20, 20, false, false, 0, 0, 0, 20)][InlineData(40, 0, true, false, 0, 0, 40, 0)]
    [InlineData(0, 20, true, false, 0, 0, 0, 20)][InlineData(0, 0, true, false, 0, 0, 0, 0)]
    public async Task SharedEndpointRulesReachNativeLines(double width, double height, bool diagonal, bool reverse, double x1, double y1, double x2, double y2)
    {
        LayoutComponent component = Component(); component.Bounds = new(5, 6, width, height); var line = (LineLayoutContent)component.Content!; line.Diagonal = diagonal; line.Reverse = reverse;
        XDocument xml = await Export([component]); XElement element = xml.Descendants(Draw + "line").Single();
        Assert.Equal(new[] { 5 + x1, 6 + y1, 5 + x2, 6 + y2 }, Coordinates(element)); Assert.Empty(xml.Descendants(Draw + "image"));
    }

    /// <summary>四种起止装饰都是无填色独立原生路径，圆/椭圆使用精确弧，端点朝向由路径坐标表达。</summary>
    /// <param name="kind">现有模型装饰。</param>
    [Theory][InlineData(LineCapStyle.Circle)][InlineData(LineCapStyle.Square)][InlineData(LineCapStyle.Diamond)][InlineData(LineCapStyle.Arrow)]
    public async Task BothCapsKeepNativeOutlinedPaths(LineCapStyle kind)
    {
        LayoutComponent component = Component(); var line = (LineLayoutContent)component.Content!;
        line.StartCap = new() { Style = kind, Width = 3, Height = 5 }; line.EndCap = new() { Style = kind, Width = 7, Height = 9 };
        XDocument xml = await Export([component]); XElement group = xml.Descendants(Draw + "g").Single(); XElement[] paths = group.Elements(Draw + "path").ToArray();
        Assert.Equal(2, paths.Length); Assert.Equal(Draw + "line", group.Elements().First().Name);
        foreach (XElement path in paths)
        {
            Assert.Null(path.Attribute(Draw + "transform")); Assert.Equal("0 0 1000000 1000000", path.Attribute(Svg + "viewBox")?.Value);
            Assert.Equal("none", Props(xml, path).Attribute(Draw + "fill")?.Value); string data = path.Attribute(Svg + "d")!.Value;
            Assert.Contains(kind == LineCapStyle.Circle ? " A " : " L ", data); Assert.Null(path.Attribute(Draw + "z-index"));
            Assert.Equal(kind is LineCapStyle.Square or LineCapStyle.Diamond or LineCapStyle.Circle, data.EndsWith(" Z", StringComparison.Ordinal));
        }
        Assert.Single(group.Elements().Select(e => e.Attribute(Draw + "style-name")!.Value).Distinct());
    }

    /// <summary>不同空隙不能压成ODF单一gap，按实际长度输出原生平端线段并截取最后一段。</summary>
    [Fact]
    public async Task UnequalDashGapsAndFinalPartialSegmentKeepPhysicalLengths()
    {
        LayoutComponent component = Component(); component.Bounds = new(5, 6, 9.5, 0); var line = (LineLayoutContent)component.Content!;
        line.StrokeWidth = 72 / 25.4; line.DashPattern = [2, 1, 3, 2];
        XDocument xml = await Export([component]); XElement[] segments = xml.Descendants(Draw + "line").ToArray();
        Assert.Equal(3, segments.Length); double[][] expected = [[5, 6, 7, 6], [8, 6, 11, 6], [13, 6, 14.5, 6]];
        for (int i = 0; i < segments.Length; i++) { Assert.Equal(expected[i], Coordinates(segments[i])); Assert.Equal("butt", Props(xml, segments[i]).Attribute(Svg + "stroke-linecap")?.Value); }
    }

    /// <summary>31项奇数原周期的62项规范副本可以完整消费，不能再截回32项。</summary>
    [Fact]
    public async Task LongCanonicalDashCycleIsNotTruncated()
    {
        LayoutComponent component = Component(); component.Bounds = new(5, 6, 600, 0); var line = (LineLayoutContent)component.Content!;
        line.StrokeWidth = 72 / 25.4; line.DashPattern = LineDashPattern.Normalize(Enumerable.Range(1, 31).Select(x => (double)x));
        XDocument xml = await Export([component]); Assert.Equal(23, xml.Descendants(Draw + "line").Count());
        Assert.Equal(new[] { 592d, 6d, 605d, 6d }, Coordinates(xml.Descendants(Draw + "line").Last()));
    }

    /// <summary>线条沿正式准备和PNG/SVG既有0.1磅下限，单位不随输出框毫米变化。</summary>
    /// <param name="width">输入磅值。</param><param name="expected">规范后的磅值。</param>
    [Theory][InlineData(-1, .1)][InlineData(0, .1)][InlineData(.01, .1)][InlineData(1, 1)][InlineData(2, 2)]
    public async Task DedicatedWidthUsesPreparedPointMinimum(double width, double expected)
    {
        LayoutComponent component = Component(); ((LineLayoutContent)component.Content!).StrokeWidth = width;
        XDocument xml = await Export([component]); Assert.Equal(expected.ToString("0.######", CultureInfo.InvariantCulture) + "pt", Props(xml, xml.Descendants(Draw + "line").Single()).Attribute(Svg + "stroke-width")?.Value);
    }

    /// <summary>六档颜色alpha用于描边而不是填色，零alpha仍有可编辑线段。</summary>
    /// <param name="alpha">alpha字节。</param>
    [Theory][InlineData(0)][InlineData(1)][InlineData(127)][InlineData(128)][InlineData(254)][InlineData(255)]
    public async Task ColorKeepsRgbAndStrokeOpacity(int alpha)
    {
        LayoutComponent component = Component(); ((LineLayoutContent)component.Content!).Color = $"#{alpha:X2}123456";
        XDocument xml = await Export([component]); XElement p = Props(xml, xml.Descendants(Draw + "line").Single());
        Assert.Equal("#123456", p.Attribute(Svg + "stroke-color")?.Value); Assert.Equal("none", p.Attribute(Draw + "fill")?.Value);
        Assert.InRange(Math.Abs(double.Parse(p.Attribute(Svg + "stroke-opacity")!.Value[..^1], CultureInfo.InvariantCulture) - alpha / 255d * 100), 0, .000001);
    }

    /// <summary>专用笔画与普通组件装饰互不覆盖；底色、线段/装饰、选定边框依次绘制。</summary>
    [Fact]
    public async Task OrdinaryComponentDecorationsKeepTheirOwnUnitsAndOrder()
    {
        LayoutComponent component = Component(); component.Background = "#80112233"; component.BorderLines = ReportBorderLines.Bottom; component.BorderWidth = 2;
        ((LineLayoutContent)component.Content!).StartCap.Style = LineCapStyle.Arrow;
        XDocument xml = await Export([component]); XElement[] nodes = xml.Descendants(Draw + "g").Single().Elements().ToArray();
        Assert.Equal(new[] { "rect", "line", "path", "line" }, nodes.Select(e => e.Name.LocalName));
        Assert.Equal("2pt", Props(xml, nodes[1]).Attribute(Svg + "stroke-width")?.Value);
        Assert.Equal("0.529167mm", Props(xml, nodes[^1]).Attribute(Svg + "stroke-width")?.Value);
    }

    /// <summary>全透明不扩大向外墨迹；任何可见线帽都包含在后置原生格拒绝范围。</summary>
    /// <param name="alpha">线条/线帽alpha。</param>
    [Theory][InlineData(0)][InlineData(1)]
    public async Task CapOutwardInkCannotCoverLaterNativeCells(int alpha)
    {
        LayoutComponent component = Component(); component.Bounds = new(10, 20, 20, 0); var line = (LineLayoutContent)component.Content!;
        line.Color = $"#{alpha:X2}123456"; line.StartCap = new() { Style = LineCapStyle.Circle, Width = 12, Height = 12 };
        LayoutComponent text = new() { Bounds = new(8, 19, 1, 2), Content = new TextLayoutContent { Text = "框外文字" } };
        if (alpha == 0) Assert.Contains("框外文字", (await Export([component, text])).ToString());
        else Assert.Contains("绘图之后存在重叠", (await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component, text]))).Message);
    }

    /// <summary>容器与隐藏对象沿用准备坐标，相同笔画可跨表复用；未使用的线帽尺寸不生效。</summary>
    [Fact]
    public async Task ContainersVisibilityAndSharedStylesKeepPreparedSemantics()
    {
        LayoutComponent hidden = Component(); hidden.IsVisible = false; ((LineLayoutContent)hidden.Content!).Color = "invalid";
        LayoutComponent first = Component(); ((LineLayoutContent)first.Content!).StartCap.Width = double.NaN;
        XDocument xml = await Export([new LayoutComponent { Bounds = new(10, 20, 100, 100), Content = new ContainerLayoutContent { Components = [first, hidden] } }], [Component()]);
        XElement[] lines = xml.Descendants(Draw + "line").ToArray(); Assert.Equal(2, lines.Length); Assert.Equal(new[] { 15d, 26d, 55d, 46d }, Coordinates(lines[0]));
        Assert.Single(lines.Select(e => e.Attribute(Draw + "style-name")!.Value).Distinct()); Assert.Equal(2, xml.Descendants(Table + "table").Count());
    }

    /// <summary>无效模型、未规范节奏和有界输出超限明确拒绝，不忽略样式或只输出半条线。</summary>
    /// <param name="variant">无效字段。</param>
    [Theory][InlineData("nan")][InlineData("infinity")][InlineData("color")][InlineData("named")][InlineData("cap-kind")][InlineData("cap-nan")]
    [InlineData("cap-null")][InlineData("dash-zero")][InlineData("dash-odd")][InlineData("dash-nan")][InlineData("negative")][InlineData("tiny")][InlineData("limit")]
    public async Task InvalidLineInputsFailBeforeOutput(string variant)
    {
        LayoutComponent component = Component(); var line = (LineLayoutContent)component.Content!;
        switch (variant)
        {
            case "nan": line.StrokeWidth = double.NaN; break;
            case "infinity": line.StrokeWidth = double.PositiveInfinity; break;
            case "color": line.Color = "invalid"; break;
            case "named": line.Color = "Blue"; break;
            case "cap-kind": line.StartCap.Style = (LineCapStyle)999; break;
            case "cap-nan": line.StartCap.Style = LineCapStyle.Circle; line.StartCap.Width = double.NaN; break;
            case "cap-null": line.StartCap = null!; break;
            case "dash-zero": line.DashPattern = [1, 0]; break;
            case "dash-odd": line.DashPattern = [1, 2, 3]; break;
            case "dash-nan": line.DashPattern = [1, double.NaN]; break;
            case "negative": component.Bounds = new(5, 6, -1, 20); break;
            case "tiny": component.Bounds = new(5, 6, 1e-8, 0); break;
            case "limit": component.Bounds = new(5, 6, 1000, 0); line.StrokeWidth = .1; line.DashPattern = [.1, .1]; break;
        }
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export([component]));
    }

    /// <summary>正式JSON准备会规范奇数虚线；文件导出失败不改变快照或流。</summary>
    /// <param name="valid">成功或非法色。</param>
    [Theory][InlineData(true)][InlineData(false)]
    public async Task FormalFacadePreservesPreparedSnapshotAndAtomicStream(bool valid)
    {
        using Report report = new(); await report.LoadContentAsync($$$"""
            {"pages":[{"bands":[{"kind":"ReportTitle","height":30,"components":[{"$type":"line","name":"Line","left":5,"top":6,"width":40,"height":20,"color":"{{{(valid ? "#80123456" : "invalid")}}}","strokeWidth":2,"dashPattern":[1,2,3],"startCap":{"style":"Circle","width":4,"height":6},"endCap":{"style":"Arrow","width":3,"height":5}}]}]}]}
            """, "line.json");
        await report.PrepareAsync(); var snapshot = report.PreparedPages; using MemoryStream output = new();
        if (valid) { await report.ExportAsync(RenderFormat.Ods, output); Assert.Equal(2, Read(output.ToArray()).Descendants(Draw + "path").Count()); }
        else { await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, output)); Assert.Equal(0, output.Length); }
        Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>创建无普通装饰的两磅对角线。</summary>
    private static LayoutComponent Component() => new() { Bounds = new(5, 6, 40, 20), Content = new LineLayoutContent { Color = "#123456", StrokeWidth = 2 } };
    /// <summary>走正式渲染服务，每组组件是一张工作表。</summary>
    private static async Task<XDocument> Export(params LayoutComponent[][] sheets)
    {
        ReportLayoutDocument layout = new(); foreach (var components in sheets) layout.Pages.Add(new() { Width = 1200, Height = 160, Bands = [new() { Components = components.ToList() }] });
        return Read((await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = layout })).Content);
    }
    /// <summary>读取真实ZIP内容部件。</summary>
    private static XDocument Read(byte[] bytes) { using ZipArchive zip = new(new MemoryStream(bytes), ZipArchiveMode.Read); using Stream stream = zip.GetEntry("content.xml")!.Open(); return XDocument.Load(stream); }
    /// <summary>沿引用读取实际图形样式。</summary>
    private static XElement Props(XDocument xml, XElement element) => xml.Descendants(Style + "style").Single(e => e.Attribute(Style + "name")!.Value == element.Attribute(Draw + "style-name")!.Value).Element(Style + "graphic-properties")!;
    /// <summary>按固定顺序解析毫米线段坐标。</summary>
    private static double[] Coordinates(XElement element) => new[] { "x1", "y1", "x2", "y2" }.Select(key => double.Parse(element.Attribute(Svg + key)!.Value[..^2], CultureInfo.InvariantCulture)).ToArray();
}

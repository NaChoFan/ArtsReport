using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>
/// 包含 XLSX Open XML 包结构和单元格输出测试。
/// </summary>
public sealed class XlsxExportTests
{
    /// <summary>打印默认保持100%物理尺寸且不叠加页边距；适应页面策略仅属于单次请求。</summary>
    [Fact]
    public async Task PrintScalingIsExplicitAndRequestScoped()
    {
        XlsxReportExporter exporter = new();
        foreach (bool fit in new[] { false, true, false })
        {
            var result = await exporter.RenderAsync(new() { LayoutDocument = new() { Pages = [new()
                { Width = 210, Height = 297, Bands = [new() { Components = [new()
                    { Bounds = new(10, 15, 40, 8), Content = new TextLayoutContent { Text = "原始位置" } }] }] }] },
                FormatOptions = fit ? new XlsxExportOptions { FitToPage = true } : null });
            XlsxSchemaValidationTests.AssertValid(result.Content);
            using MemoryStream stream = new(result.Content);
            using ZipArchive archive = new(stream, ZipArchiveMode.Read);
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
            XElement setup = Assert.Single(sheet.Descendants(s + "pageSetup"));
            Assert.Equal(fit ? null : "100", setup.Attribute("scale")?.Value);
            Assert.Equal(fit ? "1" : "0", setup.Attribute("fitToWidth")?.Value);
            Assert.Equal(fit ? "1" : "0", setup.Attribute("fitToHeight")?.Value);
            Assert.Equal(fit ? "1" : "0", Assert.Single(sheet.Descendants(s + "pageSetUpPr")).Attribute("fitToPage")?.Value);
            Assert.Equal("0", Assert.Single(sheet.Descendants(s + "printOptions")).Attribute("horizontalCentered")?.Value);
            Assert.All(Assert.Single(sheet.Descendants(s + "pageMargins")).Attributes(), margin => Assert.Equal("0", margin.Value));
            Assert.Equal("B2", Assert.Single(sheet.Descendants(s + "c")).Attribute("r")?.Value);
        }
    }

    /// <summary>自定义纸张与绘图共存时共享同一个关系部件，两个引用不能互相覆盖。</summary>
    [Fact]
    public async Task CustomPaperAndDrawingRelationshipsCoexist()
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new()
            { Pages = [new() { Width = 80, Height = 200, Bands = [new() { Components = [
                new() { Bounds = new(0, 0, 10, 10), Content = new ShapeLayoutContent() }
            ] }] }] } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace r = "http://schemas.openxmlformats.org/package/2006/relationships";
        XElement[] relationships = LoadXml(archive, "xl/worksheets/_rels/sheet1.xml.rels").Descendants(r + "Relationship").ToArray();
        Assert.Equal(2, relationships.Length);
        Assert.Equal(new[] { "rId1", "rId2" }, relationships.Select(item => item.Attribute("Id")!.Value));
        Assert.Contains(relationships, item => item.Attribute("Target")!.Value == "../drawings/drawing1.xml");
        Assert.Contains(relationships, item => item.Attribute("Target")!.Value == "../printerSettings/printerSettings1.bin");
        Assert.Single(archive.Entries.Where(entry => entry.FullName == "xl/worksheets/_rels/sheet1.xml.rels"));
    }

    /// <summary>标准及自定义页面不能依赖 Excel 默认打印纸张，非法尺寸应使用一致的 A4 回退。</summary>
    [Theory]
    [InlineData(210, 297, "9", "portrait")]
    [InlineData(297, 210, "9", "landscape")]
    [InlineData(297, 420, "8", "portrait")]
    [InlineData(148, 210, "11", "portrait")]
    [InlineData(215.9, 279.4, "1", "portrait")]
    [InlineData(355.6, 215.9, "5", "landscape")]
    [InlineData(80.5, 200, null, "portrait")]
    [InlineData(200, 80.5, null, "landscape")]
    [InlineData(0, 0, "9", "portrait")]
    public async Task PagePaperSizeIsPreserved(double width, double height, string? paperSize, string orientation)
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new()
            { Pages = [new() { Width = width, Height = height }] } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement setup = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(s + "pageSetup"));
        Assert.Equal(paperSize ?? "0", setup.Attribute("paperSize")?.Value);
        Assert.Equal(orientation, setup.Attribute("orientation")?.Value);
        Assert.Null(setup.Attribute("paperWidth"));
        Assert.Null(setup.Attribute("paperHeight"));
        var part = archive.GetEntry("xl/printerSettings/printerSettings1.bin");
        if (paperSize is not null) { Assert.Null(part); return; }
        Assert.NotNull(part);
        using BinaryReader reader = new(part.Open());
        byte[] data = reader.ReadBytes(220);
        Assert.Equal(220, data.Length);
        Assert.Equal(220, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(68)));
        Assert.Equal(15u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(72)));
        Assert.Equal(width > height ? 2 : 1, System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(76)));
        Assert.Equal((short)(Math.Max(width, height) * 10), System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(80)));
        Assert.Equal((short)(Math.Min(width, height) * 10), System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(82)));
    }

    /// <summary>每个显式文本段落保留布局行高倍率并清零段前段后间距，空行也不能被合并。</summary>
    [Theory]
    [InlineData(0, 2400)]
    [InlineData(1, 2000)]
    [InlineData(1.5, 3000)]
    [InlineData(2, 4000)]
    public async Task TextDrawingPreservesLineSpacing(double factor, int expected)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 20, 30), FontSize = 20,
                Content = new TextLayoutContent { Text = "首行\r\n\r\n末行", LineHeight = factor } },
            new() { Bounds = new(0, 0, 20, 30), Content = new ShapeLayoutContent() }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        XElement[] paragraphs = drawing.Descendants(a + "p").ToArray();
        Assert.Equal(new[] { "首行", "", "末行" }, paragraphs.Select(p => p.Element(a + "r")!.Element(a + "t")!.Value));
        Assert.All(paragraphs, paragraph =>
        {
            XElement properties = paragraph.Element(a + "pPr")!;
            Assert.Equal(expected, (int)properties.Element(a + "lnSpc")!.Element(a + "spcPts")!.Attribute("val")!);
            Assert.Equal("0", properties.Element(a + "spcBef")!.Element(a + "spcPts")!.Attribute("val")!.Value);
            Assert.Equal("0", properties.Element(a + "spcAft")!.Element(a + "spcPts")!.Attribute("val")!.Value);
        });
    }

    /// <summary>图片内边距使用原始毫米偏移，亚毫米值不能被单位转换抬高到一毫米。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(.25)]
    public async Task PicturePaddingKeepsExactDrawingOffset(double padding)
    {
        const string pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 2, 2), Content = new PictureLayoutContent
                { Source = pixel, PaddingLeft = padding, PaddingTop = padding, PaddingRight = padding, PaddingBottom = padding } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XElement anchor = Assert.Single(LoadXml(archive, "xl/drawings/drawing1.xml").Root!.Elements());
        Assert.Equal((long)(padding * 36000), (long)anchor.Element(xdr + "from")!.Element(xdr + "colOff")!);
        Assert.Equal((long)(padding * 36000), (long)anchor.Element(xdr + "from")!.Element(xdr + "rowOff")!);
        Assert.Equal((long)((2 - padding * 2) * 36000), (long)anchor.Element(xdr + "ext")!.Attribute("cx")!);
        Assert.Equal((long)((2 - padding * 2) * 36000), (long)anchor.Element(xdr + "ext")!.Attribute("cy")!);
    }

    /// <summary>小图表与条码不应被导出器放大，零偏移也不能错误变成一毫米。</summary>
    [Theory]
    [InlineData(8, 4)]
    [InlineData(.25, .5)]
    [InlineData(.05, .075)]
    public async Task SmallDrawingsKeepLayoutSizeAndZeroOffsets(double width, double height)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, width, height), Content = new ChartLayoutContent { Kind = ChartKind.Bar,
                Points = [new() { Category = "一", Value = 1 }] } },
            new() { Bounds = new(0, 0, width, height), Content = new BarcodeLayoutContent
                { Kind = BarcodeKind.Code128, Value = "1", Modules = [true, false, true] } },
            new() { Bounds = new(0, 0, width, height), Content = new ShapeLayoutContent { Kind = ShapeKind.Rectangle } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        Assert.Equal(3, drawing.Root!.Elements().Count());
        Assert.All(drawing.Root.Elements(), anchor =>
        {
            Assert.Equal((long)(width * 36000), (long)anchor.Element(xdr + "ext")!.Attribute("cx")!);
            Assert.Equal((long)(height * 36000), (long)anchor.Element(xdr + "ext")!.Attribute("cy")!);
            Assert.Equal("0", anchor.Element(xdr + "from")!.Element(xdr + "colOff")!.Value);
            Assert.Equal("0", anchor.Element(xdr + "from")!.Element(xdr + "rowOff")!.Value);
        });
    }

    /// <summary>文本框每一种部分边框都只绘制指定边，背景和文字不能因自定义几何丢失。</summary>
    [Theory]
    [InlineData(ReportBorderLines.Left)]
    [InlineData(ReportBorderLines.Top)]
    [InlineData(ReportBorderLines.Right)]
    [InlineData(ReportBorderLines.Bottom)]
    [InlineData(ReportBorderLines.Left | ReportBorderLines.Bottom)]
    [InlineData(ReportBorderLines.Top | ReportBorderLines.Right | ReportBorderLines.Bottom)]
    public async Task TextDrawingPreservesPartialBorders(ReportBorderLines borders)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 20, 10), BorderLines = borders, BorderColor = "#123456", BorderWidth = 2,
                Background = "#FEDCBA", Content = new TextLayoutContent { Text = "部分边框" } },
            new() { Bounds = new(0, 0, 20, 10), Content = new TextLayoutContent { Text = "第二层" } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement shape = LoadXml(archive, "xl/drawings/drawing1.xml").Descendants(xdr + "sp").First();
        XElement properties = shape.Element(xdr + "spPr")!;
        XElement[] paths = properties.Descendants(a + "path").ToArray();
        Assert.Equal("0", paths[0].Attribute("stroke")?.Value);
        Assert.Equal("norm", paths[0].Attribute("fill")?.Value);
        Assert.Single(paths[0].Elements(a + "close"));
        Dictionary<ReportBorderLines, string> edges = new()
        {
            [ReportBorderLines.Left] = "0,0;0,100000", [ReportBorderLines.Top] = "0,0;100000,0",
            [ReportBorderLines.Right] = "100000,0;100000,100000", [ReportBorderLines.Bottom] = "0,100000;100000,100000"
        };
        Assert.Equal(edges.Where(edge => (borders & edge.Key) != 0).Select(edge => edge.Value),
            paths.Skip(1).Select(path => string.Join(";", path.Descendants(a + "pt").Select(point => $"{point.Attribute("x")!.Value},{point.Attribute("y")!.Value}"))));
        Assert.All(paths.Skip(1), path =>
        {
            Assert.Equal("none", path.Attribute("fill")?.Value);
            Assert.Equal("1", path.Attribute("stroke")?.Value);
            Assert.Empty(path.Elements(a + "close"));
        });
        Assert.Equal("FEDCBA", properties.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val")?.Value);
        Assert.Equal("19050", properties.Element(a + "ln")?.Attribute("w")?.Value);
        Assert.Equal("123456", properties.Element(a + "ln")?.Descendants(a + "srgbClr").Single().Attribute("val")?.Value);
        Assert.Equal("部分边框", Assert.Single(shape.Descendants(a + "t")).Value);
    }

    /// <summary>单个普通文本与形状交叠时也转为绘图，不能永远停留在形状下方的单元格层。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TextAndShapeOverlapPreservesEitherLayerOrder(bool textOnTop)
    {
        LayoutComponent text = new() { Bounds = new(0, 0, 20, 10), Content = new TextLayoutContent { Text = "层序文字" } };
        LayoutComponent shape = new() { Bounds = new(0, 0, 20, 10), Content = new ShapeLayoutContent { FillColor = "#FF0000" } };
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = textOnTop ? [shape, text] : [text, shape] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement[] anchors = LoadXml(archive, "xl/drawings/drawing1.xml").Root!.Elements().ToArray();
        Assert.Equal(2, anchors.Length);
        Assert.Equal("层序文字", Assert.Single(anchors[textOnTop ? 1 : 0].Descendants(a + "t")).Value);
        Assert.Empty(anchors[textOnTop ? 0 : 1].Descendants(a + "t"));
        Assert.Empty(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(s + "c"));
    }

    /// <summary>交错图片、图表、形状和文本框必须保持布局层序，同时关系编号仍指向正确分类部件。</summary>
    [Fact]
    public async Task MixedDrawingOrderPreservesLayoutAndRelationships()
    {
        const string pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        LayoutComponent Shape() => new() { Bounds = new(0, 0, 40, 25), Content = new ShapeLayoutContent { Kind = ShapeKind.Rectangle } };
        LayoutComponent Picture() => new() { Bounds = new(0, 0, 40, 25), Content = new PictureLayoutContent { Source = pixel } };
        LayoutComponent Text(string value) => new() { Bounds = new(0, 0, 40, 25), Content = new TextLayoutContent { Text = value } };
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            Shape(), Text("底层文本"), new() { Bounds = new(0, 0, 40, 25), Content = new ChartLayoutContent
                { Kind = ChartKind.Bar, Points = [new() { Category = "一", Value = 3 }] } }, Picture(), Shape(), Text("顶层文本"), Picture()
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        XElement[] anchors = drawing.Root!.Elements().ToArray();
        Assert.Equal(new[] { "sp", "sp", "graphicFrame", "pic", "sp", "sp", "pic" },
            anchors.Select(anchor => anchor.Elements().Single(element => element.Name.LocalName is "sp" or "pic" or "graphicFrame").Name.LocalName));
        Assert.Equal(Enumerable.Range(1, 7).Select(id => id.ToString()), drawing.Descendants(xdr + "cNvPr").Select(p => p.Attribute("id")!.Value));
        Assert.Equal("底层文本", Assert.Single(anchors[1].Descendants(a + "t")).Value);
        Assert.Equal("顶层文本", Assert.Single(anchors[5].Descendants(a + "t")).Value);
        Assert.Equal("rId3", Assert.Single(drawing.Descendants(c + "chart")).Attribute(r + "id")?.Value);
        Assert.Equal(new[] { "rId1", "rId2" }, drawing.Descendants(a + "blip").Select(p => p.Attribute(r + "embed")?.Value));
        XNamespace package = "http://schemas.openxmlformats.org/package/2006/relationships";
        var relationships = LoadXml(archive, "xl/drawings/_rels/drawing1.xml.rels").Descendants(package + "Relationship")
            .ToDictionary(p => p.Attribute("Id")!.Value, p => p.Attribute("Target")!.Value);
        Assert.Equal("../charts/chart1_1.xml", relationships["rId3"]);
        Assert.Equal("../media/image1_1.png", relationships["rId1"]);
        Assert.Equal("../media/image1_2.png", relationships["rId2"]);
        Assert.NotNull(archive.GetEntry("xl/charts/chart1_1.xml"));
        Assert.NotNull(archive.GetEntry("xl/media/image1_2.png"));
    }

    /// <summary>容器偏移参与重叠检测和锚点定位，导出不修改原始局部坐标。</summary>
    [Theory]
    [InlineData(12, true)]
    [InlineData(22, false)]
    public async Task NestedTextOverlapUsesAbsoluteCoordinates(double top, bool overlaps)
    {
        LayoutComponent child = new() { Bounds = new(1, 2, 20, 10), Content = new TextLayoutContent { Text = "容器文本" } };
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(10, 10, 50, 50), Content = new ContainerLayoutContent { Components = [child] } },
            new() { Bounds = new(11, top, 20, 10), Content = new TextLayoutContent { Text = "页面文本" } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.Equal(new LayoutRectangle(1, 2, 20, 10), child.Bounds);
        if (!overlaps) { Assert.Null(archive.GetEntry("xl/drawings/drawing1.xml")); return; }
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        Assert.Equal(2, drawing.Descendants(xdr + "from").Count());
        Assert.All(drawing.Descendants(xdr + "from"), origin =>
        {
            Assert.Equal("1", origin.Element(xdr + "col")?.Value);
            Assert.Equal("1", origin.Element(xdr + "row")?.Value);
        });
    }

    /// <summary>完全/局部重叠文本保留为两层可编辑文本框；相接和隐藏对象不触发绘图。</summary>
    [Theory]
    [InlineData(0, true, true)]
    [InlineData(5, true, true)]
    [InlineData(20, true, false)]
    [InlineData(0, false, false)]
    public async Task OverlappingTextsPreserveEditableDrawing(double secondLeft, bool visible, bool drawingExpected)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 20, 10), Bold = true, FontSize = 14, Foreground = "#123456",
                Content = new TextLayoutContent { Text = " 第一层\n=1+2", WordWrap = false } },
            new() { Bounds = new(secondLeft, 0, 20, 10), IsVisible = visible,
                Content = new TextLayoutContent { Text = "第二层" } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        if (!drawingExpected)
        {
            Assert.Null(archive.GetEntry("xl/drawings/drawing1.xml"));
            Assert.Equal(visible ? 2 : 1, sheet.Descendants(s + "c").Count());
            return;
        }
        Assert.Empty(sheet.Descendants(s + "c"));
        Assert.Empty(sheet.Descendants(s + "mergeCell"));
        Assert.Single(sheet.Descendants(s + "drawing"));
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        Assert.Equal(new[] { " 第一层", "=1+2", "第二层" }, drawing.Descendants(a + "t").Select(t => t.Value));
        Assert.Equal(2, drawing.Descendants(xdr + "oneCellAnchor").Count());
        Assert.All(drawing.Descendants(xdr + "cNvSpPr"), p => Assert.Equal("1", p.Attribute("txBox")?.Value));
        Assert.Equal("none", drawing.Descendants(a + "bodyPr").First().Attribute("wrap")?.Value);
        Assert.Equal("1400", drawing.Descendants(a + "rPr").First().Attribute("sz")?.Value);
        Assert.Equal("1", drawing.Descendants(a + "rPr").First().Attribute("b")?.Value);
        Assert.Equal("123456", drawing.Descendants(a + "rPr").First().Descendants(a + "srgbClr").Single().Attribute("val")?.Value);
        Assert.Equal(secondLeft == 0 ? "0" : "1", drawing.Descendants(xdr + "from").Last().Element(xdr + "col")?.Value);
        Assert.Contains("/xl/drawings/drawing1.xml", LoadXml(archive, "[Content_Types].xml").ToString());
        Assert.Contains("../drawings/drawing1.xml", LoadXml(archive, "xl/worksheets/_rels/sheet1.xml.rels").ToString());
    }

    /// <summary>文本的显式换行开关必须成为样式的一部分，不能丢失或被另一个样式覆盖。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TextWordWrapIsPreserved(bool wordWrap)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { FontFamily = "Arial", Bounds = new(0, 0, 25, 20), Content = new TextLayoutContent { Text = "第一行\n第二行", WordWrap = wordWrap } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement cell = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "c"));
        int styleIndex = int.Parse(cell.Attribute("s")!.Value);
        XElement style = LoadXml(archive, "xl/styles.xml").Descendants(ns + "cellXfs").Elements(ns + "xf").ElementAt(styleIndex);
        Assert.Equal(wordWrap ? "1" : "0", style.Element(ns + "alignment")?.Attribute("wrapText")?.Value ?? "0");
        Assert.Equal("第一行\n第二行", Assert.Single(cell.Descendants(ns + "t")).Value);
    }

    /// <summary>没有单元格覆盖属性时仍继承表格字体和颜色，并启用表格默认换行。</summary>
    [Fact]
    public async Task PlainTableCellsInheritTableStyleAndWrap()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { FontFamily = "Courier New", FontSize = 16, Foreground = "#123456", Bounds = new(0, 0, 40, 16),
                Content = new TableLayoutContent { Rows = [new() { Height = 16, Cells = [new() { Text = "继承样式" }] }] } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement cell = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "c"));
        XDocument styles = LoadXml(archive, "xl/styles.xml");
        XElement style = styles.Descendants(ns + "cellXfs").Elements(ns + "xf").ElementAt(int.Parse(cell.Attribute("s")!.Value));
        XElement font = styles.Descendants(ns + "fonts").Elements(ns + "font").ElementAt(int.Parse(style.Attribute("fontId")!.Value));
        Assert.Equal("Courier New", font.Element(ns + "name")?.Attribute("val")?.Value);
        Assert.Equal("16", font.Element(ns + "sz")?.Attribute("val")?.Value);
        Assert.Equal("FF123456", font.Element(ns + "color")?.Attribute("rgb")?.Value);
        Assert.Equal("1", style.Element(ns + "alignment")?.Attribute("wrapText")?.Value);
    }

    /// <summary>过大坐标会在生成百万行列之前给出明确容量错误，而不是静默缩小页面。</summary>
    [Fact]
    public async Task ImpossibleGridSizeIsRejectedBeforeWriting()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 1E12, 10), Content = new TextLayoutContent { Text = "巨大坐标" } }
        ] }] }] };
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }));
        Assert.Contains("最大行列数", error.Message);
    }

    /// <summary>超出 Excel 单行/列尺寸限制的对象拆成物理网格并合并，总毫米尺寸不能被裁短。</summary>
    [Theory]
    [InlineData(1000, 500)]
    [InlineData(200, 300)]
    public async Task OversizedObjectsSplitWithoutChangingTotalSize(double widthMm, double heightMm)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, widthMm, heightMm), Content = new TextLayoutContent { Text = "大尺寸对象" } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        double[] heights = sheet.Descendants(ns + "row").Select(row => double.Parse(row.Attribute("ht")!.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.All(heights, height => Assert.InRange(height, .000001, 409));
        Assert.Equal(heightMm / 25.4 * 72, heights.Sum(), 4);
        double[] widths = sheet.Descendants(ns + "col").Select(column => double.Parse(column.Attribute("width")!.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.All(widths, width => Assert.InRange(width, .000001, 255));
        double pixels = widths.Sum(width => Math.Truncate((256 * width + Math.Truncate(128d / 7)) / 256 * 7));
        Assert.Equal(Math.Round(widthMm / 25.4 * 96), pixels);
        XElement merge = Assert.Single(sheet.Descendants(ns + "mergeCell"));
        Assert.Equal(merge.Attribute("ref")?.Value, Assert.Single(sheet.Descendants(ns + "dimension")).Attribute("ref")?.Value);
        Assert.Equal("大尺寸对象", Assert.Single(sheet.Descendants(ns + "t")).Value);
    }

    /// <summary>旁侧对象把逻辑表头切成三行时，冻结应止于完整表头底部。</summary>
    [Fact]
    public async Task FreezePaneFollowsLogicalHeaderBottom()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 50, 16), Content = new TableLayoutContent { Rows = [
                new() { Height = 8, Cells = [new() { Text = "表头" }] },
                new() { Height = 8, Cells = [new() { Text = "数据" }] }] } },
            new() { Bounds = new(60, 2, 10, 2), Content = new TextLayoutContent { Text = "旁注" } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement pane = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "pane"));
        Assert.Equal("3", pane.Attribute("ySplit")?.Value);
        Assert.Equal("A4", pane.Attribute("topLeftCell")?.Value);
    }

    /// <summary>1 英寸宽度按 Normal 字体度量逆算应为 96 像素，不能用任意每毫米字符数近似。</summary>
    [Fact]
    public async Task ColumnWidthUsesNormalFontPixelMetric()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 25.4, 8), Content = new TextLayoutContent { Text = "一英寸" } }
        ] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement column = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "col"));
        double width = double.Parse(column.Attribute("width")!.Value, System.Globalization.CultureInfo.InvariantCulture);
        double pixels = Math.Truncate((256 * width + Math.Truncate(128d / 7)) / 256 * 7);
        Assert.Equal(96, pixels);
    }

    /// <summary>同一旧 25×8mm 格子内的三个相邻对象必须各自保存，空隙也作为独立行列保留。</summary>
    [Fact]
    public async Task AdjacentSmallObjectsDoNotOverwriteEachOther()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 3, 2), Content = new TextLayoutContent { Text = "左" } },
            new() { Bounds = new(4, 0, 3, 2), Content = new TextLayoutContent { Text = "右" } },
            new() { Bounds = new(0, 3, 3, 1), Content = new TextLayoutContent { Text = "下" } }
        ] }] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        var cells = sheet.Descendants(ns + "c").ToDictionary(cell => cell.Attribute("r")!.Value, cell => cell.Descendants(ns + "t").Single().Value);
        Assert.Equal(3, cells.Count);
        Assert.Equal("左", cells["A1"]);
        Assert.Equal("右", cells["C1"]);
        Assert.Equal("下", cells["A3"]);
        var heights = sheet.Descendants(ns + "row").Take(2).Sum(row => double.Parse(row.Attribute("ht")!.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(3 / 25.4 * 72, heights, 5);
    }

    /// <summary>容器子对象使用累积绝对坐标，并进入同一动态样式目录。</summary>
    [Fact]
    public async Task NestedObjectsKeepAbsolutePositionAndStyles()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(10, 10, 30, 30), Content = new ContainerLayoutContent { Components = [
                new() { Bounds = new(1, 2, 2, 2), Bold = true, Foreground = "#123456", Content = new TextLayoutContent { Text = "子对象" } }
            ] } }
        ] }] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XElement cell = Assert.Single(sheet.Descendants(ns + "c"));
        Assert.Equal("B2", cell.Attribute("r")?.Value);
        Assert.NotEqual("0", cell.Attribute("s")?.Value);
        Assert.Contains(LoadXml(archive, "xl/styles.xml").Descendants(ns + "color"), color => color.Attribute("rgb")?.Value == "FF123456");
    }

    /// <summary>表格物理行高按毫米转磅，合并覆盖的空行仍写出高度；后置表格不能取消已有冻结表头。</summary>
    [Fact]
    public async Task TableRowHeightsAndPrintScalingArePreserved()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 40, 38.1), Content = new TableLayoutContent { Rows = [
                new() { Height = 12.7, Cells = [new() { Text = "合并", RowSpan = 2 }] },
                new() { Height = 25.4, Cells = [] }] } },
            new() { Bounds = new(50, 32, 40, 12.7), Content = new TableLayoutContent { Rows = [
                new() { Height = 12.7, Cells = [new() { Text = "后置表格" }] }] } }
        ] }] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        var rows = sheet.Descendants(ns + "row").ToDictionary(row => row.Attribute("r")!.Value);
        Assert.Equal("36", rows["1"].Attribute("ht")?.Value);
        // 后置表格顶部落在原第二行内时，统一坐标网格将它分成两段，总高度必须不变。
        double secondHeight = double.Parse(rows["2"].Attribute("ht")!.Value, System.Globalization.CultureInfo.InvariantCulture)
            + double.Parse(rows["3"].Attribute("ht")!.Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(72, secondHeight, 5);
        Assert.Equal("1", rows["2"].Attribute("customHeight")?.Value);
        // 合并外沿需要空白样式格，但任何延续格都不能重复写入业务内容。
        Assert.All(rows["2"].Elements(ns + "c"), cell =>
        {
            Assert.Null(cell.Element(ns + "v"));
            Assert.All(cell.Descendants(ns + "t"), text => Assert.Empty(text.Value));
        });
        Assert.Equal("frozen", Assert.Single(sheet.Descendants(ns + "pane")).Attribute("state")?.Value);
        Assert.Equal("0", Assert.Single(sheet.Descendants(ns + "pageSetUpPr")).Attribute("fitToPage")?.Value);
        Assert.Equal("sheetPr", sheet.Root!.Elements().First().Name.LocalName);
    }

    /// <summary>相同共享导出器逐次读取策略，默认不把业务文本升级成可执行公式。</summary>
    [Fact]
    public async Task FormulaPolicyIsOptInAndRequestScoped()
    {
        XlsxReportExporter exporter = new();
        ReportLayoutDocument layout = new() { Pages = [CreatePage(1, "=1+2", false)] };
        foreach (bool allow in new[] { false, true, false })
        {
            RenderResult result = await exporter.RenderAsync(new() { LayoutDocument = layout,
                FormatOptions = allow ? new XlsxExportOptions { AllowFormulas = true } : null });
            XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
            using ZipArchive archive = new(stream, ZipArchiveMode.Read);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XElement cell = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "c"));
            if (allow) Assert.Equal("1+2", Assert.Single(cell.Elements(ns + "f")).Value);
            else
            {
                Assert.Empty(cell.Elements(ns + "f"));
                Assert.Equal("inlineStr", cell.Attribute("t")?.Value);
                Assert.Equal("=1+2", Assert.Single(cell.Descendants(ns + "t")).Value);
            }
        }
    }

    /// <summary>超过 Excel 有效精度的编号、小数和非有限数值必须保留原文，不能写出已损坏的数字。</summary>
    [Theory]
    [InlineData("123456789012345678")]
    [InlineData("-123456789012345678")]
    [InlineData("0.123456789012345678")]
    [InlineData("1.23456789012345678E+20")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1E+999")]
    [InlineData("1E-999")]
    public async Task UnsafeNumericTextRemainsExact(string value)
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [CreatePage(1, value, false)] } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement cell = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "c"));
        Assert.Equal("inlineStr", cell.Attribute("t")?.Value);
        Assert.Equal(value, Assert.Single(cell.Descendants(ns + "t")).Value);
    }

    /// <summary>精度范围内的常见金额和科学计数值继续保持可计算的原生数值。</summary>
    [Theory]
    [InlineData("123456789012345", "123456789012345")]
    [InlineData("0.000125", "0.000125")]
    [InlineData("-42.5", "-42.5")]
    [InlineData("1.25E+6", "1250000")]
    public async Task SafeNumbersRemainNumeric(string value, string expected)
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [CreatePage(1, value, false)] } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement cell = Assert.Single(LoadXml(archive, "xl/worksheets/sheet1.xml").Descendants(ns + "c"));
        Assert.Null(cell.Attribute("t"));
        Assert.Equal(expected, Assert.Single(cell.Elements(ns + "v")).Value);
    }

    /// <summary>
    /// 验证每个报表页面生成独立工作表，文本、数值、表格和合并单元格均写入标准部件。
    /// </summary>
    [Fact]
    public async Task XlsxExporterCreatesValidWorkbookPartsAndTypedCells()
    {
        ReportLayoutDocument layout = new()
        {
            Pages = [CreatePage(1, "销售报表", true), CreatePage(2, "第二页", false)],
        };

        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Xlsx,
        });

        Assert.Equal(RenderFormat.Xlsx, result.Format);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", result.ContentType);
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        Assert.NotNull(archive.GetEntry("xl/styles.xml"));
        Assert.NotNull(archive.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.NotNull(archive.GetEntry("xl/worksheets/sheet2.xml"));

        XDocument workbook = LoadXml(archive, "xl/workbook.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(2, workbook.Descendants(spreadsheet + "sheet").Count());

        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        Assert.Contains(sheet.Descendants(spreadsheet + "t"), element => element.Value == "销售报表");
        Assert.Contains(sheet.Descendants(spreadsheet + "v"), element => element.Value == "125.5");
        // 标题的 50mm 右边界把第二逻辑列再分割，跨两逻辑列的表格单元格覆盖三个物理列。
        Assert.Contains(sheet.Descendants(spreadsheet + "mergeCell"), element => element.Attribute("ref")?.Value == "A2:C3");
    }

    /// <summary>
    /// 验证前导零标识符按文本保存，避免 Excel 自动移除编码前缀。
    /// </summary>
    [Fact]
    public async Task XlsxExporterPreservesLeadingZeroIdentifiersAsText()
    {
        ReportLayoutPage page = CreatePage(1, "00123", false);
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext
        {
            LayoutDocument = new ReportLayoutDocument { Pages = [page] },
        });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement cell = Assert.Single(sheet.Descendants(spreadsheet + "c"));
        Assert.Equal("inlineStr", cell.Attribute("t")?.Value);
        Assert.Equal("00123", cell.Descendants(spreadsheet + "t").Single().Value);
    }

    /// <summary>验证 RTF 富文本以原生 inlineStr Run 保留字符级样式，而不是降级成单一纯文本。</summary>
    [Fact]
    public async Task XlsxExporterWritesRtfCharacterStylesAsInlineRichText()
    {
        const string rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}{\f1 Courier New;}}{\colortbl;\red9\green105\blue218;}\uc1\f0\fs24\cf1 \u23500?\u25991?\u26412?\par Normal \b bold\b0  \f1\i italic\i0\f0  \ul under\ulnone\tab 42}";
        LayoutComponent component = new()
        {
            Bounds = new LayoutRectangle(0, 0, 90, 24),
            FontFamily = "Arial",
            Background = "#F0F6FC",
            BorderLines = ReportBorderLines.All,
            Content = new RichTextLayoutContent { IsRtf = true, Content = rtf },
        };
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components = [component] }] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement cell = Assert.Single(sheet.Descendants(spreadsheet + "c"));
        Assert.Equal("inlineStr", cell.Attribute("t")?.Value);
        Assert.NotEqual("0", cell.Attribute("s")?.Value);
        XElement Run(string text) => Assert.Single(cell.Descendants(spreadsheet + "r").Where(run => run.Element(spreadsheet + "t")?.Value == text));
        Assert.NotNull(Run("bold").Element(spreadsheet + "rPr")?.Element(spreadsheet + "b"));
        Assert.NotNull(Run("italic").Element(spreadsheet + "rPr")?.Element(spreadsheet + "i"));
        Assert.Equal("Courier New", Run("italic").Element(spreadsheet + "rPr")?.Element(spreadsheet + "rFont")?.Attribute("val")?.Value);
        Assert.Equal("single", Run("under").Element(spreadsheet + "rPr")?.Element(spreadsheet + "u")?.Attribute("val")?.Value);
        XElement firstRun = Assert.Single(cell.Descendants(spreadsheet + "r").Where(run => run.Element(spreadsheet + "t")?.Value.Contains("富文本", StringComparison.Ordinal) == true));
        Assert.Equal("12", firstRun.Element(spreadsheet + "rPr")?.Element(spreadsheet + "sz")?.Attribute("val")?.Value);
        Assert.Equal("FF0969DA", firstRun.Element(spreadsheet + "rPr")?.Element(spreadsheet + "color")?.Attribute("rgb")?.Value);
        Assert.Contains("富文本\nNormal bold italic under    42", string.Concat(cell.Descendants(spreadsheet + "t").Select(item => item.Value)), StringComparison.Ordinal);
    }

    /// <summary>验证公式、首行冻结和横向打印设置写入标准 Open XML 节点。</summary>
    [Fact]
    public async Task XlsxExporterWritesFormulaFreezePaneAndPageSetup()
    {
        ReportLayoutPage page = new()
        {
            Width = 297, Height = 210,
            Bands = [new LayoutBand { Components = [new LayoutComponent
            {
                Bounds = new LayoutRectangle(0, 0, 100, 20),
                Content = new TableLayoutContent { Rows = [new TableLayoutRow { Cells = [new TableLayoutCell { Text = "金额" }] }, new TableLayoutRow { Cells = [new TableLayoutCell { Text = "=SUM(A3:A9)" }] }] },
            }] }],
        };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext
        {
            LayoutDocument = new ReportLayoutDocument { Pages = [page] },
            FormatOptions = new XlsxExportOptions { AllowFormulas = true, FitToPage = true },
        });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal("SUM(A3:A9)", Assert.Single(sheet.Descendants(spreadsheet + "f")).Value);
        Assert.Equal("frozen", Assert.Single(sheet.Descendants(spreadsheet + "pane")).Attribute("state")?.Value);
        Assert.Equal("landscape", Assert.Single(sheet.Descendants(spreadsheet + "pageSetup")).Attribute("orientation")?.Value);
        Assert.Equal("1", Assert.Single(sheet.Descendants(spreadsheet + "pageSetup")).Attribute("fitToWidth")?.Value);
    }
    /// <summary>验证 Data URL 图片写入 media、drawing 和关系部件，不再退化为占位文本。</summary>
    [Fact]
    public async Task XlsxExporterEmbedsDataUrlPicture()
    {
        const string pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        ReportLayoutPage page = new() { Bands = [new LayoutBand { Components = [new LayoutComponent { Bounds = new LayoutRectangle(0, 0, 30, 20), Content = new PictureLayoutContent { Source = pixel } }] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("xl/media/image1_1.png"));
        Assert.NotNull(archive.GetEntry("xl/drawings/drawing1.xml"));
        Assert.NotNull(archive.GetEntry("xl/drawings/_rels/drawing1.xml.rels"));
        Assert.NotNull(archive.GetEntry("xl/worksheets/_rels/sheet1.xml.rels"));
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Single(sheet.Descendants(spreadsheet + "drawing"));
        Assert.DoesNotContain(sheet.Descendants(spreadsheet + "t"), item => item.Value.Contains("[图片]", StringComparison.Ordinal));
    }

    /// <summary>验证布局中的字体、字号、前景色、背景色、粗体和斜体进入动态 XLSX 样式。</summary>
    [Fact]
    public async Task XlsxExporterWritesDynamicTextStyle()
    {
        LayoutComponent styledText = new()
        {
            Bounds = new LayoutRectangle(0, 0, 60, 8),
            Content = new TextLayoutContent { Text = "重点金额", HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Bottom, Angle = 30 },
            FontFamily = "Microsoft YaHei",
            FontSize = 14,
            Foreground = "#123456",
            Background = "#FEDCBA",
            Bold = true,
            Italic = true,
            FormatString = "#,##0.00",
        };
        ReportLayoutPage page = new() { Bands = [new LayoutBand { Components = [styledText] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument styles = LoadXml(archive, "xl/styles.xml");
        XElement dynamicFont = styles.Descendants(spreadsheet + "font").Last();
        Assert.Equal("Microsoft YaHei", dynamicFont.Element(spreadsheet + "name")?.Attribute("val")?.Value);
        Assert.Equal("14", dynamicFont.Element(spreadsheet + "sz")?.Attribute("val")?.Value);
        Assert.Equal("FF123456", dynamicFont.Element(spreadsheet + "color")?.Attribute("rgb")?.Value);
        Assert.NotNull(dynamicFont.Element(spreadsheet + "b"));
        Assert.NotNull(dynamicFont.Element(spreadsheet + "i"));
        XElement dynamicFill = styles.Descendants(spreadsheet + "fill").Last();
        Assert.Equal("solid", dynamicFill.Element(spreadsheet + "patternFill")?.Attribute("patternType")?.Value);
        Assert.Equal("FFFEDCBA", dynamicFill.Descendants(spreadsheet + "fgColor").Single().Attribute("rgb")?.Value);
        XElement numberFormat = Assert.Single(styles.Descendants(spreadsheet + "numFmt"));
        Assert.Equal("#,##0.00", numberFormat.Attribute("formatCode")?.Value);
        Assert.Equal("164", styles.Descendants(spreadsheet + "cellXfs").Descendants(spreadsheet + "xf").Last().Attribute("numFmtId")?.Value);
        XElement alignment = Assert.Single(styles.Descendants(spreadsheet + "cellXfs").Descendants(spreadsheet + "xf").Last().Elements(spreadsheet + "alignment"));
        Assert.Equal("center", alignment.Attribute("horizontal")?.Value);
        Assert.Equal("bottom", alignment.Attribute("vertical")?.Value);
        Assert.Equal("120", alignment.Attribute("textRotation")?.Value);
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        Assert.Equal("3", Assert.Single(sheet.Descendants(spreadsheet + "c")).Attribute("s")?.Value);
    }

    /// <summary>
    /// 验证顺时针与逆时针角度转换为不同的 OOXML 旋转编码，并参与动态样式去重。
    /// </summary>
    [Fact]
    public async Task XlsxExporterMapsClockwiseAndCounterClockwiseTextRotation()
    {
        LayoutComponent clockwise = new()
        {
            Bounds = new LayoutRectangle(0, 0, 40, 8),
            Content = new TextLayoutContent { Text = "顺时针", Angle = 45 },
        };
        LayoutComponent counterClockwise = new()
        {
            Bounds = new LayoutRectangle(45, 0, 40, 8),
            Content = new TextLayoutContent { Text = "逆时针", Angle = -45 },
        };
        ReportLayoutPage page = new() { Bands = [new LayoutBand { Components = [clockwise, counterClockwise] }] };

        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument styles = LoadXml(archive, "xl/styles.xml");
        List<XElement> dynamicStyles = styles.Descendants(spreadsheet + "cellXfs").Elements(spreadsheet + "xf").Skip(3).ToList();
        Assert.Equal(2, dynamicStyles.Count);
        Assert.Equal("135", dynamicStyles[0].Element(spreadsheet + "alignment")?.Attribute("textRotation")?.Value);
        Assert.Equal("45", dynamicStyles[1].Element(spreadsheet + "alignment")?.Attribute("textRotation")?.Value);
        Assert.All(dynamicStyles, style => Assert.Equal("1", style.Attribute("applyAlignment")?.Value));
    }
    /// <summary>验证 FRX 对象的独立四边框、颜色和线宽进入 XLSX 动态样式。</summary>
    [Fact]
    public async Task XlsxExporterWritesIndependentColoredBorders()
    {
        LayoutComponent borderedText = new()
        {
            Bounds = new LayoutRectangle(0, 0, 60, 8),
            Content = new TextLayoutContent { Text = "局部边框" },
            BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom,
            BorderColor = "#336699",
            BorderWidth = 2,
        };
        ReportLayoutPage page = new() { Bands = [new LayoutBand { Components = [borderedText] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument styles = LoadXml(archive, "xl/styles.xml");
        XElement border = styles.Descendants(spreadsheet + "border").Last();
        Assert.Equal("medium", border.Element(spreadsheet + "left")?.Attribute("style")?.Value);
        Assert.Equal("FF336699", border.Element(spreadsheet + "left")?.Element(spreadsheet + "color")?.Attribute("rgb")?.Value);
        Assert.Null(border.Element(spreadsheet + "right")?.Attribute("style"));
        Assert.Null(border.Element(spreadsheet + "top")?.Attribute("style"));
        Assert.Equal("medium", border.Element(spreadsheet + "bottom")?.Attribute("style")?.Value);
        XElement cellStyle = styles.Descendants(spreadsheet + "cellXfs").Descendants(spreadsheet + "xf").Last();
        Assert.Equal("2", cellStyle.Attribute("borderId")?.Value);
        Assert.Equal("1", cellStyle.Attribute("applyBorder")?.Value);
    }
    /// <summary>
    /// 验证表格单元格的数字格式、对齐和独立边框进入原生 XLSX 动态样式。
    /// </summary>
    [Fact]
    public async Task XlsxExporterWritesTableCellFormatAlignmentAndBorders()
    {
        TableLayoutCell cell = new()
        {
            Text = "1234.5",
            ColumnSpan = 2,
            RowSpan = 1,
            FormatString = "#,##0.00",
            HorizontalAlignment = TextHorizontalAlignment.Right,
            VerticalAlignment = TextVerticalAlignment.Bottom,
            BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom,
            BorderColor = "#336699",
            BorderWidth = 2,
        };
        LayoutComponent table = new()
        {
            Bounds = new LayoutRectangle(0, 0, 80, 10),
            Content = new TableLayoutContent { Rows = [new TableLayoutRow { Height = 8, Cells = [cell] }] },
        };
        ReportLayoutPage page = new() { Bands = [new LayoutBand { Components = [table] }] };

        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument styles = LoadXml(archive, "xl/styles.xml");
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XElement anchor = Assert.Single(sheet.Descendants(spreadsheet + "c"), item => (string?)item.Attribute("r") == "A1");
        XElement style = styles.Descendants(spreadsheet + "cellXfs").Elements(spreadsheet + "xf").ElementAt(int.Parse((string)anchor.Attribute("s")!));
        Assert.Equal("164", style.Attribute("numFmtId")?.Value);
        Assert.Equal("1", style.Attribute("applyAlignment")?.Value);
        Assert.Equal("1", style.Attribute("applyBorder")?.Value);
        XElement alignment = Assert.Single(style.Elements(spreadsheet + "alignment"));
        Assert.Equal("right", alignment.Attribute("horizontal")?.Value);
        Assert.Equal("bottom", alignment.Attribute("vertical")?.Value);
        XElement border = styles.Root!.Element(spreadsheet + "borders")!.Elements().ElementAt(int.Parse((string)style.Attribute("borderId")!));
        Assert.Equal("medium", border.Element(spreadsheet + "left")?.Attribute("style")?.Value);
        Assert.Equal("medium", border.Element(spreadsheet + "bottom")?.Attribute("style")?.Value);
        Assert.Null(border.Element(spreadsheet + "right")?.Attribute("style"));
        Assert.Equal("FF336699", border.Element(spreadsheet + "left")?.Element(spreadsheet + "color")?.Attribute("rgb")?.Value);
        Assert.Equal("1234.5", anchor.Element(spreadsheet + "v")?.Value);
        XElement continuation = Assert.Single(sheet.Descendants(spreadsheet + "c"), item => (string?)item.Attribute("r") == "B1");
        Assert.Null(continuation.Element(spreadsheet + "v"));
        Assert.Contains("A1:B1", sheet.Descendants(spreadsheet + "mergeCell").Select(item => item.Attribute("ref")?.Value));
    }
    /// <summary>
    /// 验证柱状图、折线图和饼图写入原生 Chart、Drawing、关系及内容类型部件，不再输出文本占位。
    /// </summary>
    [Fact]
    public async Task XlsxExporterWritesNativeBarLineAndPieCharts()
    {
        ChartLayoutPoint[] points =
        [
            new ChartLayoutPoint { Category = "一月", Value = 12.5 },
            new ChartLayoutPoint { Category = "二月", Value = 18 },
        ];
        LayoutComponent CreateChart(string name, ChartKind kind, double top) => new()
        {
            SourceName = name,
            Bounds = new LayoutRectangle(0, top, 100, 55),
            Content = new ChartLayoutContent { Title = name, Kind = kind, Points = points.Select(point => new ChartLayoutPoint { Category = point.Category, Value = point.Value }).ToList() },
        };
        ReportLayoutPage page = new()
        {
            Bands = [new LayoutBand { Components = [CreateChart("柱状销售", ChartKind.Bar, 0), CreateChart("折线趋势", ChartKind.Line, 60), CreateChart("饼图占比", ChartKind.Pie, 120)] }],
        };

        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("xl/drawings/drawing1.xml"));
        Assert.NotNull(archive.GetEntry("xl/drawings/_rels/drawing1.xml.rels"));
        XNamespace chart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        string[] chartElements = ["barChart", "lineChart", "pieChart"];
        for (int index = 0; index < chartElements.Length; index++)
        {
            string path = $"xl/charts/chart1_{index + 1}.xml";
            Assert.NotNull(archive.GetEntry(path));
            XDocument chartDocument = LoadXml(archive, path);
            Assert.Single(chartDocument.Descendants(chart + chartElements[index]));
            Assert.Equal(["一月", "二月"], chartDocument.Descendants(chart + "strLit").Descendants(chart + "v").Select(item => item.Value));
            Assert.Equal(["12.5", "18"], chartDocument.Descendants(chart + "numLit").Descendants(chart + "v").Select(item => item.Value));
        }
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        XNamespace spreadsheetDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        Assert.Equal(3, drawing.Descendants(spreadsheetDrawing + "graphicFrame").Count());
        XDocument relationships = LoadXml(archive, "xl/drawings/_rels/drawing1.xml.rels");
        Assert.Equal(3, relationships.Root!.Elements().Count(item => item.Attribute("Type")?.Value.EndsWith("/chart", StringComparison.Ordinal) == true));
        XDocument contentTypes = LoadXml(archive, "[Content_Types].xml");
        Assert.Equal(3, contentTypes.Root!.Elements().Count(item => item.Attribute("ContentType")?.Value == "application/vnd.openxmlformats-officedocument.drawingml.chart+xml"));
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Single(sheet.Descendants(spreadsheet + "drawing"));
        Assert.DoesNotContain(sheet.Descendants(spreadsheet + "t"), item => item.Value.Contains("[图表]", StringComparison.Ordinal));
    }
    private static ReportLayoutPage CreatePage(int pageNumber, string title, bool includeTable)
    {
        List<LayoutComponent> components =
        [
            new LayoutComponent
            {
                SourceName = "Title",
                Bounds = new LayoutRectangle(0, 0, 50, 8),
                Content = new TextLayoutContent { Text = title },
            },
        ];
        if (includeTable)
        {
            components.Add(new LayoutComponent
            {
                SourceName = "Table",
                Bounds = new LayoutRectangle(0, 8, 100, 24),
                Content = new TableLayoutContent
                {
                    Rows =
                    [
                        new TableLayoutRow { Cells = [new TableLayoutCell { Text = "金额", ColumnSpan = 2, RowSpan = 2 }] },
                        new TableLayoutRow { Cells = [new TableLayoutCell { Text = "125.5" }] },
                    ],
                },
            });
        }

        return new ReportLayoutPage
        {
            PageNumber = pageNumber,
            Width = 210,
            Height = 297,
            Bands = [new LayoutBand { SourceName = "Band", Kind = ArtsReport.Core.ReportBandKind.ReportTitle, Bounds = new LayoutRectangle(0, 0, 210, 40), Components = components }],
        };
    }

    private static XDocument LoadXml(ZipArchive archive, string path)
    {
        using Stream stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    /// <summary>验证一维条码与 QR 模块被栅格化为原生 PNG Drawing，而不是退化成单元格占位文本。</summary>
    [Fact]
    public async Task XlsxExporterEmbedsLinearAndMatrixBarcodesAsPngDrawings()
    {
        BarcodeLayoutContent linear = new()
        {
            Kind = BarcodeKind.Code128,
            Value = "ABC123",
            Modules = [true, false, true, true, false, false, true, false, true],
        };
        BarcodeLayoutContent qr = new()
        {
            Kind = BarcodeKind.QrCode,
            Value = "二维码",
            MatrixSize = 3,
            Modules = [true, true, true, true, false, true, true, true, true],
        };
        ReportLayoutPage page = new()
        {
            Bands = [new LayoutBand { Components =
            [
                new LayoutComponent { Bounds = new LayoutRectangle(0, 0, 60, 20), Content = linear },
                new LayoutComponent { Bounds = new LayoutRectangle(70, 0, 25, 25), Content = qr },
            ] }],
        };

        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        ZipArchiveEntry[] media = archive.Entries.Where(entry => entry.FullName.StartsWith("xl/media/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, media.Length);
        foreach (ZipArchiveEntry entry in media)
        {
            using Stream image = entry.Open();
            byte[] signature = new byte[8];
            Assert.Equal(8, image.Read(signature));
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, signature);
        }
        XDocument drawing = LoadXml(archive, "xl/drawings/drawing1.xml");
        XNamespace spreadsheetDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        Assert.Equal(2, drawing.Descendants(spreadsheetDrawing + "pic").Count());
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.DoesNotContain(sheet.Descendants(spreadsheet + "t"), item => item.Value.Contains("[条码]", StringComparison.Ordinal));
    }}

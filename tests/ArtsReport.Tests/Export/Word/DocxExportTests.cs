using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Word;

/// <summary>验证 DOCX 导出器生成可由 Word/LibreOffice 识别的 Open XML 包。</summary>
public sealed class DocxExportTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>普通文本所有边框组合保留背景和可编辑文字，部分边框不能自动闭合为全框。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    public async Task TextBoxBackgroundAndSelectedBordersRemainEditable(int flags)
    {
        ReportBorderLines lines = (ReportBorderLines)flags;
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(10, 20, 40, 15), Background = "#ABCDEF", BorderLines = lines,
                BorderColor = "#123456", BorderWidth = 2, Content = new TextLayoutContent { Text = "原生背景边框" } }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        XElement appearance = Assert.Single(document.Descendants(wps + "spPr"));
        Assert.Equal("ABCDEF", (string?)appearance.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val"));
        XElement stroke = Assert.Single(appearance.Elements(a + "ln"));
        if (lines == ReportBorderLines.None) Assert.NotNull(stroke.Element(a + "noFill"));
        else
        {
            Assert.Equal("19050", (string?)stroke.Attribute("w"));
            Assert.Equal("123456", (string?)stroke.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val"));
        }
        if (lines is ReportBorderLines.None or ReportBorderLines.All)
            Assert.Equal("rect", (string?)appearance.Element(a + "prstGeom")?.Attribute("prst"));
        else
        {
            XElement paths = appearance.Element(a + "custGeom")!.Element(a + "pathLst")!;
            XElement background = Assert.Single(paths.Elements().Where(path => (string?)path.Attribute("stroke") == "0"));
            Assert.NotNull(background.Element(a + "close"));
            XElement[] edges = paths.Elements().Where(path => (string?)path.Attribute("stroke") == "1").ToArray();
            var sides = new[] { (ReportBorderLines.Left, "0", "0", "0", "100000"),
                (ReportBorderLines.Top, "0", "0", "100000", "0"),
                (ReportBorderLines.Right, "100000", "0", "100000", "100000"),
                (ReportBorderLines.Bottom, "0", "100000", "100000", "100000") };
            Assert.Equal(sides.Count(side => lines.HasFlag(side.Item1)), edges.Length);
            foreach (var side in sides.Where(side => lines.HasFlag(side.Item1)))
                Assert.Contains(edges, edge => (string?)edge.Element(a + "moveTo")?.Element(a + "pt")?.Attribute("x") == side.Item2
                    && (string?)edge.Element(a + "moveTo")?.Element(a + "pt")?.Attribute("y") == side.Item3
                    && (string?)edge.Element(a + "lnTo")?.Element(a + "pt")?.Attribute("x") == side.Item4
                    && (string?)edge.Element(a + "lnTo")?.Element(a + "pt")?.Attribute("y") == side.Item5);
            Assert.All(edges, edge => { Assert.Equal("none", (string?)edge.Attribute("fill")); Assert.Null(edge.Element(a + "close")); });
        }
        Assert.Equal("原生背景边框", Assert.Single(document.Descendants(W + "t")).Value);
        Assert.Empty(archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
    }

    /// <summary>纵向合并三行的边框只形成外轮廓，不能在延续格内重复绘制上下接缝。</summary>
    [Theory]
    [InlineData(ReportBorderLines.All)]
    [InlineData(ReportBorderLines.Top | ReportBorderLines.Bottom)]
    [InlineData(ReportBorderLines.None)]
    public async Task MergedCellBordersOnlyDrawOuterEdges(ReportBorderLines lines)
    {
        TableLayoutContent table = new() { Rows = [
            new() { Height = 10, Cells = [new() { Text = "合并", RowSpan = 3, BorderLines = lines }] },
            new() { Height = 10 }, new() { Height = 10 }
        ] };
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(0, 0, 40, 30), Content = table }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XElement[] borders = LoadXml(archive, "word/document.xml").Descendants(W + "tcBorders").ToArray();
        Assert.Equal(3, borders.Length);
        for (int row = 0; row < 3; row++)
        {
            Assert.Equal(row == 0 && lines.HasFlag(ReportBorderLines.Top) ? "single" : "nil", (string?)borders[row].Element(W + "top")?.Attribute(W + "val"));
            Assert.Equal(row == 2 && lines.HasFlag(ReportBorderLines.Bottom) ? "single" : "nil", (string?)borders[row].Element(W + "bottom")?.Attribute(W + "val"));
            Assert.Equal(lines.HasFlag(ReportBorderLines.Left) ? "single" : "nil", (string?)borders[row].Element(W + "left")?.Attribute(W + "val"));
            Assert.Equal(lines.HasFlag(ReportBorderLines.Right) ? "single" : "nil", (string?)borders[row].Element(W + "right")?.Attribute(W + "val"));
        }
    }

    /// <summary>普通多行文本行高按布局字号倍率输出，默认值与自定义倍率均不依赖Word自动行距。</summary>
    [Theory]
    [InlineData(0, "288")]
    [InlineData(1, "240")]
    [InlineData(1.5, "360")]
    public async Task TextLineHeightUsesExactLayoutSpacing(double factor, string expected)
    {
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(0, 0, 40, 30), FontSize = 12, Content = new TextLayoutContent { Text = "第一行\n第二行", LineHeight = factor } }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XElement spacing = Assert.Single(document.Descendants(W + "spacing"));
        Assert.Equal(expected, (string?)spacing.Attribute(W + "line"));
        Assert.Equal("exact", (string?)spacing.Attribute(W + "lineRule"));
        Assert.Equal("0", (string?)spacing.Attribute(W + "before"));
        Assert.Equal("0", (string?)spacing.Attribute(W + "after"));
        Assert.Single(document.Descendants(W + "br"));
    }

    /// <summary>普通文本旋转使用原生变换，保留可编辑文字与原尺寸；非法浮点角度不写入XML。</summary>
    [Theory]
    [InlineData(0, null)]
    [InlineData(90, "5400000")]
    [InlineData(-45.5, "-2730000")]
    [InlineData(450, "5400000")]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    public async Task TextRotationPreservesEditableText(double angle, string? expected)
    {
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(10, 20, 40, 15), Content = new TextLayoutContent { Text = "旋转文字", Angle = angle } }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement transform = Assert.Single(document.Descendants(a + "xfrm"));
        Assert.Equal(expected, (string?)transform.Attribute("rot"));
        Assert.Equal("1440000", (string?)transform.Element(a + "ext")?.Attribute("cx"));
        Assert.Equal("540000", (string?)transform.Element(a + "ext")?.Attribute("cy"));
        Assert.Equal("旋转文字", Assert.Single(document.Descendants(W + "t")).Value);
        Assert.Empty(archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
    }

    /// <summary>换行选项按文本框独立写入，关闭自动换行不能删除显式换行或污染后续对象。</summary>
    [Fact]
    public async Task TextBoxesPreserveIndependentWordWrapAndExplicitBreaks()
    {
        List<LayoutComponent> components = [
            new() { Bounds = new(0, 0, 30, 20), Content = new TextLayoutContent { Text = "关闭\n显式换行", WordWrap = false } },
            new() { Bounds = new(0, 25, 30, 20), Content = new TextLayoutContent { Text = "默认自动换行" } },
            new() { Bounds = new(0, 50, 30, 20), Content = new TextLayoutContent { Text = "再次关闭", WordWrap = false } }
        ];
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
            { Pages = [new() { Bands = [new() { Components = components }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        Assert.Equal(new[] { "none", "square", "none" }, document.Descendants(wps + "bodyPr").Select(body => (string?)body.Attribute("wrap")));
        Assert.Single(document.Descendants(W + "br"));
        Assert.Equal(new[] { "关闭", "显式换行", "默认自动换行", "再次关闭" }, document.Descendants(W + "t").Select(text => text.Value));
    }

    /// <summary>混合文字、图片和形状的层序取自布局顺序，不受坐标或媒体编号干扰。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedDrawingOrderFollowsLayout(bool reverse)
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        List<LayoutComponent> components = [
            new() { SourceName = "文字", Bounds = new(20, 20, 40, 30), Content = new TextLayoutContent { Text = "前后层序" } },
            new() { SourceName = "图片", Bounds = new(15, 15, 40, 30), Content = new PictureLayoutContent { Source = $"data:image/png;base64,{png}" } },
            new() { SourceName = "形状", Bounds = new(10, 10, 40, 30), Content = new ShapeLayoutContent { Kind = ShapeKind.Rectangle } }
        ];
        if (reverse) components.Reverse();
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
            { Pages = [new() { Bands = [new() { Components = components }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XElement[] anchors = LoadXml(archive, "word/document.xml").Descendants(wp + "anchor").ToArray();
        Assert.Equal(components.Select(component => component.SourceName), anchors.Select(anchor => (string?)anchor.Element(wp + "docPr")?.Attribute("name")));
        Assert.Equal(new[] { 1, 2, 3 }, anchors.Select(anchor => (int)anchor.Attribute("relativeHeight")!));
        Assert.Equal(new[] { 1, 2, 3 }, anchors.Select(anchor => (int)anchor.Element(wp + "docPr")!.Attribute("id")!));
        Assert.Single(archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
    }

    /// <summary>部分边线、显式无边框及继承样式均保留为原生边框，不能回退为固定黑色全框。</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(ReportBorderLines.None, true)]
    [InlineData(ReportBorderLines.Top | ReportBorderLines.Bottom, true)]
    [InlineData(ReportBorderLines.Left | ReportBorderLines.Right, true)]
    public async Task TableCellBordersPreserveOverrides(ReportBorderLines? lines, bool overrideStyle)
    {
        TableLayoutCell cell = new() { Text = "边框", BorderLines = lines,
            BorderColor = overrideStyle ? "#ABCDEF" : null, BorderWidth = overrideStyle ? 2 : null };
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(0, 0, 50, 10), BorderColor = "#123456", BorderWidth = 1.5,
                Content = new TableLayoutContent { Rows = [new() { Height = 10, Cells = [cell] }] } }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XElement borders = Assert.Single(LoadXml(archive, "word/document.xml").Descendants(W + "tcBorders"));
        var sides = new[] { ("top", ReportBorderLines.Top), ("left", ReportBorderLines.Left),
            ("bottom", ReportBorderLines.Bottom), ("right", ReportBorderLines.Right) };
        Assert.Equal(4, borders.Elements().Count());
        foreach (var (name, flag) in sides)
        {
            XElement border = borders.Element(W + name)!;
            bool visible = (lines ?? ReportBorderLines.All).HasFlag(flag);
            Assert.Equal(visible ? "single" : "nil", (string?)border.Attribute(W + "val"));
            Assert.Equal(visible ? (overrideStyle ? "ABCDEF" : "123456") : null, (string?)border.Attribute(W + "color"));
            Assert.Equal(visible ? (overrideStyle ? "12" : "9") : null, (string?)border.Attribute(W + "sz"));
        }
    }

    /// <summary>垂直对齐必须保存在原生单元格中，纵向合并延续格须继承，文字不能重复。</summary>
    [Theory]
    [InlineData(TextVerticalAlignment.Top, "top")]
    [InlineData(TextVerticalAlignment.Center, "center")]
    [InlineData(TextVerticalAlignment.Bottom, "bottom")]
    public async Task MergedTableCellsPreserveVerticalAlignment(TextVerticalAlignment alignment, string expected)
    {
        TableLayoutContent table = new() { Rows = [
            new() { Height = 10, Cells = [new() { Text = "合并内容", RowSpan = 2,
                VerticalAlignment = alignment, Background = "#AABBCC" }] },
            new() { Height = 10 }
        ] };
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(10, 10, 50, 20), Content = table }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XElement[] cells = document.Descendants(W + "tcPr").ToArray();
        Assert.Equal(2, cells.Length);
        Assert.All(cells, cell =>
        {
            Assert.Equal(expected, (string?)cell.Element(W + "vAlign")?.Attribute(W + "val"));
            Assert.Equal("AABBCC", (string?)cell.Element(W + "shd")?.Attribute(W + "fill"));
        });
        Assert.Equal(new[] { "restart", "continue" }, cells.Select(cell => (string?)cell.Element(W + "vMerge")?.Attribute(W + "val")));
        Assert.Single(document.Descendants(W + "t").Where(text => text.Value == "合并内容"));
    }

    /// <summary>原点与非零位置的表格都必须保留页面锚点、固定列宽及布局行高，不能由正文流重新定位。</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(25.4, 50.8)]
    public async Task TablePreservesPagePositionAndRowGeometry(double left, double top)
    {
        TableLayoutContent table = new() { Rows = [
            new() { Height = 12.7, Cells = [new() { Text = "第一行" }] },
            new() { Height = 6.35, Cells = [new() { Text = "第二行" }] }
        ] };
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Bands = [new() { Components = [new()
            { Bounds = new(left, top, 50.8, 19.05), Content = table }] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XElement position = Assert.Single(document.Descendants(W + "tblpPr"));
        Assert.Equal("page", (string?)position.Attribute(W + "horzAnchor"));
        Assert.Equal("page", (string?)position.Attribute(W + "vertAnchor"));
        Assert.Equal((int)Math.Round(left * 1440 / 25.4), (int?)position.Attribute(W + "tblpX"));
        Assert.Equal((int)Math.Round(top * 1440 / 25.4), (int?)position.Attribute(W + "tblpY"));
        Assert.Equal("fixed", (string?)Assert.Single(document.Descendants(W + "tblLayout")).Attribute(W + "type"));
        XElement[] heights = document.Descendants(W + "trHeight").ToArray();
        Assert.Equal(new[] { 720, 360 }, heights.Select(height => (int)height.Attribute(W + "val")!));
        Assert.All(heights, height => Assert.Equal("exact", (string?)height.Attribute(W + "hRule")));
    }

    /// <summary>普通文本和表格中的首尾/连续制表符及混合换行应逐个保留成可编辑控制节点。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlainAndTableTextPreserveTabsAndMixedNewlines(bool table)
    {
        const string source = "\t首\t\t尾\t\r\n\r中\r";
        LayoutComponent component = new() { Bounds = new(0, 0, 60, 30) };
        component.Content = table
            ? new TableLayoutContent { Rows = [new() { Height = 30, Cells = [new() { Text = source }] }] }
            : new TextLayoutContent { Text = source };
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = new()
            { Pages = [new() { Bands = [new() { Components = [component] }] }] } });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XElement[] controls = document.Descendants().Where(element => element.Name == W + "t" || element.Name == W + "tab" || element.Name == W + "br").ToArray();
        string reconstructed = string.Concat(controls.Select(element => element.Name.LocalName switch { "tab" => "\t", "br" => "\n", _ => element.Value }));
        Assert.Equal("\t首\t\t尾\t\n\n中\n", reconstructed);
        Assert.Equal(4, controls.Count(element => element.Name == W + "tab"));
        Assert.All(controls, element => Assert.Equal(W + "r", element.Parent!.Name));
    }

    /// <summary>普通多行文本的换行必须位于 Run 内，不能作为段落的直接子节点。</summary>
    [Fact]
    public async Task PlainTextLineBreaksUseValidRuns()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 40, 20), Content = new TextLayoutContent { Text = "首行\n末行" } }
        ] }] }] };
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XElement lineBreak = Assert.Single(document.Descendants(W + "br"));
        Assert.Equal(W + "r", lineBreak.Parent!.Name);
        Assert.Equal(new[] { "首行", "末行" }, document.Descendants(W + "t").Select(text => text.Value));
    }

    /// <summary>使用独立 SDK 校验整个 Word 包，输出部件与 XPath，不以字符串断言替代架构验证。</summary>
    internal static void AssertValid(byte[] content)
    {
        using MemoryStream stream = new(content);
        using var document = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(stream, false);
        var validator = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019);
        string[] errors = validator.Validate(document).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    /// <summary>验证分格文本在绝对定位文本框中输出可编辑字符格、精确尺寸和独立间距。</summary>
    [Fact]
    public async Task DocxExporterWritesCellularTextAsEditableNativeGrid()
    {
        TextLayoutContent content = new() { Text = "ABCDEF", IsCellular = true };
        for (int row = 0; row < 2; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                content.Cells.Add(new CellularTextLayoutCell
                {
                    Bounds = new LayoutRectangle(column * 6, row * 8.5, 5, 7.5),
                    Text = content.Text[(row * 3) + column].ToString(),
                });
            }
        }
        LayoutComponent component = new()
        {
            SourceName = "TicketCode",
            ComponentKind = nameof(CellularTextObject),
            Bounds = new LayoutRectangle(15, 25, 17, 16),
            FontFamily = "Microsoft YaHei",
            FontSize = 12,
            BorderColor = "#336699",
            BorderWidth = 1,
            Content = content,
        };
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components = [component] }] }] };

        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        XElement textBox = Assert.Single(document.Descendants(wps + "txbx"));
        XElement table = Assert.Single(textBox.Descendants(W + "tbl"));
        Assert.Equal(["283", "57", "283", "57", "283"], table.Descendants(W + "gridCol").Select(item => item.Attribute(W + "w")?.Value));
        Assert.Equal(["425", "57", "425"], table.Descendants(W + "trHeight").Select(item => item.Attribute(W + "val")?.Value));
        Assert.All(table.Descendants(W + "trHeight"), item => Assert.Equal("exact", item.Attribute(W + "hRule")?.Value));
        Assert.Equal("ABCDEF", string.Concat(table.Descendants(W + "t").Select(item => item.Value)));
        Assert.Equal(6, table.Descendants(W + "tcBorders").Count(item => item.Elements().All(border => border.Attribute(W + "val")?.Value == "single")));
        Assert.Contains(table.Descendants(W + "tcBorders"), item => item.Elements().All(border => border.Attribute(W + "val")?.Value == "nil"));
        Assert.All(table.Descendants(W + "vAlign"), item => Assert.Equal("center", item.Attribute(W + "val")?.Value));
        XElement anchor = Assert.Single(document.Descendants(wp + "anchor"));
        Assert.Equal(["540000", "900000"], anchor.Descendants(wp + "posOffset").Select(item => item.Value));
        Assert.Equal("TicketCode", Assert.Single(anchor.Descendants(wp + "docPr")).Attribute("name")?.Value);
    }

    /// <summary>验证 PNG 图片写入媒体、关系及按毫米换算尺寸的内联 DrawingML。</summary>
    [Fact]
    public async Task DocxExporterEmbedsPictureAsNativeDrawing()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components =
        [
            new LayoutComponent { SourceName = "Logo", Bounds = new LayoutRectangle(15, 25, 40, 20), Content = new PictureLayoutContent { Source = $"data:image/png;base64,{png}" } },
            new LayoutComponent { SourceName = "Broken", Bounds = new LayoutRectangle(0, 25, 40, 10), Content = new PictureLayoutContent { Source = "not-an-image", ShowErrorImage = true } },
        ] }] }] };

        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        ZipArchiveEntry media = Assert.Single(archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
        Assert.Equal("word/media/image1.png", media.FullName);
        XDocument relationships = LoadXml(archive, "word/_rels/document.xml.rels");
        Assert.Contains(relationships.Root!.Elements(), item => item.Attribute("Type")?.Value.EndsWith("/image", StringComparison.Ordinal) == true && item.Attribute("Target")?.Value == "media/image1.png");
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XElement anchor = Assert.Single(document.Descendants(wp + "anchor").Where(item => item.Descendants(a + "blip").Any()));
        XElement extent = Assert.Single(anchor.Descendants(wp + "extent"));
        Assert.Equal("1440000", extent.Attribute("cx")?.Value);
        Assert.Equal("720000", extent.Attribute("cy")?.Value);
        Assert.Equal("1", anchor.Attribute("allowOverlap")?.Value);
        Assert.Equal(["540000", "900000"], anchor.Descendants(wp + "posOffset").Select(item => item.Value));
        Assert.Single(anchor.Descendants(wp + "wrapNone"));
        Assert.Equal("rId2", Assert.Single(document.Descendants(a + "blip")).Attribute(r + "embed")?.Value);
        Assert.Contains("▧ not-an-image", string.Concat(document.Descendants(W + "t").Select(item => item.Value)), StringComparison.Ordinal);
    }

    /// <summary>验证一维条码与 QR 模块复用共享编码器并写入 DOCX 原生 PNG Drawing。</summary>
    [Fact]
    public async Task DocxExporterEmbedsLinearAndMatrixBarcodesAsPngDrawings()
    {
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components =
        [
            new LayoutComponent { Bounds = new LayoutRectangle(0, 0, 60, 20), Content = new BarcodeLayoutContent { Kind = BarcodeKind.Code128, Value = "ABC123", Modules = [true, false, true, true, false, true] } },
            new LayoutComponent { Bounds = new LayoutRectangle(0, 25, 25, 25), Content = new BarcodeLayoutContent { Kind = BarcodeKind.QrCode, Value = "二维码", MatrixSize = 3, Modules = [true, true, true, true, false, true, true, true, true] } },
        ] }] }] };

        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.Equal(2, archive.Entries.Count(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        Assert.Equal(2, document.Descendants(wp + "anchor").Count());
        Assert.DoesNotContain(document.Descendants(W + "t"), item => item.Value.Contains("[Code128]", StringComparison.Ordinal) || item.Value.Contains("[QrCode]", StringComparison.Ordinal));
    }

    /// <summary>验证柱状、折线和饼图以非空 PNG 媒体进入 DOCX DrawingML。</summary>
    [Fact]
    public async Task DocxExporterEmbedsBasicChartsAsPngDrawings()
    {
        List<LayoutComponent> components = Enum.GetValues<ChartKind>().Select((kind, index) => new LayoutComponent
        {
            Bounds = new LayoutRectangle(0, index * 45, 80, 40),
            Content = new ChartLayoutContent { Kind = kind, Title = kind.ToString(), Series = [new ChartLayoutSeries { Name = "销售额", Color = "#336699", Points = [new ChartLayoutPoint { Category = "一月", Value = 12 }, new ChartLayoutPoint { Category = "二月", Value = 20 }] }] },
        }).ToList();
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components = components }] }] };

        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        ZipArchiveEntry[] media = archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(components.Count, media.Length);
        Assert.All(media, entry => Assert.True(entry.Length > 100));
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        Assert.Equal(components.Count, document.Descendants(wp + "anchor").Count());
        Assert.DoesNotContain(document.Descendants(W + "t"), item => item.Value.Contains("[图表]", StringComparison.Ordinal));
    }

    /// <summary>验证富文本与复选框以可编辑文本框保持内容和绝对坐标。</summary>
    [Fact]
    public async Task DocxExporterPositionsRichTextAndCheckBoxAsEditableTextBoxes()
    {
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components =
        [
            new LayoutComponent { SourceName = "Rich1", Bounds = new LayoutRectangle(12, 18, 70, 20), Content = new RichTextLayoutContent { IsHtml = true, Content = "<b>安全</b><script>内容</script>" } },
            new LayoutComponent { SourceName = "Check1", Bounds = new LayoutRectangle(15, 42, 45, 8), Content = new CheckBoxLayoutContent { IsChecked = true, Text = "已审核" } },
        ] }] }] };

        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        Assert.Equal(2, document.Descendants(wps + "txbx").Count());
        string text = string.Concat(document.Descendants(W + "t").Select(item => item.Value));
        Assert.Contains("安全内容", text, StringComparison.Ordinal);
        Assert.Contains("☑ 已审核", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", text, StringComparison.Ordinal);
        Assert.Equal(["432000", "648000"], document.Descendants(wp + "anchor").First().Descendants(wp + "posOffset").Select(item => item.Value));
    }

    /// <summary>验证 RTF 富文本在可编辑文本框中保留字符级粗斜体、下划线、字号、颜色和制表符。</summary>
    [Fact]
    public async Task DocxExporterWritesRtfCharacterStylesAsEditableRuns()
    {
        const string rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}{\f1 Courier New;}}{\colortbl;\red9\green105\blue218;}\uc1\f0\fs24\cf1 \u23500?\u25991?\u26412?\par Normal \b bold\b0  \f1\i italic\i0\f0  \ul under\ulnone\tab 42}";
        LayoutComponent component = new()
        {
            SourceName = "RtfRich",
            Bounds = new LayoutRectangle(12, 18, 90, 24),
            FontFamily = "Arial",
            Content = new RichTextLayoutContent { IsRtf = true, Content = rtf },
        };
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components = [component] }] }] };
        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XElement Run(string text) => Assert.Single(document.Descendants(W + "r").Where(run => run.Elements(W + "t").Any(item => item.Value == text)));
        Assert.NotNull(Run("bold").Element(W + "rPr")?.Element(W + "b"));
        Assert.NotNull(Run("italic").Element(W + "rPr")?.Element(W + "i"));
        Assert.Equal("single", Run("under").Element(W + "rPr")?.Element(W + "u")?.Attribute(W + "val")?.Value);
        Assert.Equal("24", Run("富文本").Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val")?.Value);
        Assert.Equal("0969DA", Run("富文本").Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value);
        Assert.Equal("Courier New", Run("italic").Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii")?.Value);
        Assert.Single(document.Descendants(W + "tab"));
        Assert.Contains("富文本Normal bold italic under42", string.Concat(document.Descendants(W + "t").Select(item => item.Value)), StringComparison.Ordinal);
    }

    /// <summary>验证矩形、圆角矩形、椭圆和反向直线输出为可编辑预设几何。</summary>
    [Fact]
    public async Task DocxExporterWritesEditableVectorShapesAndLines()
    {
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Bands = [new LayoutBand { Components =
        [
            new LayoutComponent { Bounds = new LayoutRectangle(10, 10, 30, 15), Content = new ShapeLayoutContent { Kind = ShapeKind.Rectangle, FillColor = "#FFEECC", StrokeColor = "#336699", StrokeWidth = 2 } },
            new LayoutComponent { Bounds = new LayoutRectangle(45, 10, 30, 15), Content = new ShapeLayoutContent { Kind = ShapeKind.RoundedRectangle } },
            new LayoutComponent { Bounds = new LayoutRectangle(80, 10, 20, 20), Content = new ShapeLayoutContent { Kind = ShapeKind.Ellipse } },
            new LayoutComponent { Bounds = new LayoutRectangle(10, 35, 60, 10), Content = new LineLayoutContent { Color = "#CC0000", StrokeWidth = 1.5, Reverse = true } },
        ] }] }] };
        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content); using ZipArchive archive = new(stream, ZipArchiveMode.Read); XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main"; XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        Assert.Equal(["rect", "roundRect", "ellipse", "line"], document.Descendants(a + "prstGeom").Select(item => item.Attribute("prst")?.Value));
        Assert.Equal(4, document.Descendants(wp + "anchor").Count());
        Assert.Contains(document.Descendants(a + "srgbClr"), item => item.Attribute("val")?.Value == "FFEECC");
        Assert.Contains(document.Descendants(a + "srgbClr"), item => item.Attribute("val")?.Value == "CC0000");
        Assert.Contains(document.Descendants(a + "xfrm"), item => item.Attribute("flipV")?.Value == "1");
    }

    /// <summary>验证必需 OPC 部件、Unicode 文本、运行样式、表格合并和分页设置。</summary>
    [Fact]
    public async Task DocxExporterWritesStructuredWordprocessingDocument()
    {
        ReportLayoutDocument layout = new()
        {
            Pages =
            [
                new ReportLayoutPage
                {
                    PageNumber = 1, Width = 210, Height = 297,
                    Bands = [new LayoutBand { Components =
                    [
                        new LayoutComponent { SourceName = "Title", Bounds = new LayoutRectangle(10, 10, 80, 10), Content = new TextLayoutContent { Text = "中文销售报表", HorizontalAlignment = TextHorizontalAlignment.Center }, FontFamily = "Microsoft YaHei", FontSize = 14, Bold = true, Foreground = "#123456" },
                        new LayoutComponent { SourceName = "Table1", Bounds = new LayoutRectangle(10, 30, 120, 20), BorderColor = "#336699", Content = new TableLayoutContent { Rows =
                        [
                            new TableLayoutRow { Cells = [new TableLayoutCell { Text = "合并表头", ColumnSpan = 2, Bold = true, Background = "#DDEEFF" }] },
                            new TableLayoutRow { Cells = [new TableLayoutCell { Text = "项目" }, new TableLayoutCell { Text = "金额", HorizontalAlignment = TextHorizontalAlignment.Right }] },
                        ] } },
                    ] }],
                },
                new ReportLayoutPage
                {
                    PageNumber = 2, Width = 297, Height = 210,
                    Bands = [new LayoutBand { Components = [new LayoutComponent { SourceName = "Page2", Bounds = new LayoutRectangle(10, 10, 80, 10), Content = new TextLayoutContent { Text = "第二页" } }] }],
                },
            ],
        };
        DocxReportExporter exporter = new();

        RenderResult result = await exporter.RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Docx, Title = "销售报表" });

        Assert.Equal(RenderFormat.Docx, result.Format);
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", result.ContentType);
        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("_rels/.rels"));
        Assert.NotNull(archive.GetEntry("word/styles.xml"));
        XDocument document = LoadXml(archive, "word/document.xml");
        string text = string.Concat(document.Descendants(W + "t").Select(item => item.Value));
        Assert.Contains("中文销售报表", text, StringComparison.Ordinal);
        Assert.Contains("合并表头", text, StringComparison.Ordinal);
        Assert.Contains("第二页", text, StringComparison.Ordinal);
        Assert.Contains(document.Descendants(W + "gridSpan"), item => item.Attribute(W + "val")?.Value == "2");
        Assert.Contains(document.Descendants(W + "color"), item => item.Attribute(W + "val")?.Value == "123456");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        Assert.Equal(2, document.Descendants(wps + "txbx").Count());
        XElement titleAnchor = document.Descendants(wp + "anchor").First(anchor => anchor.Descendants(W + "t").Any(item => item.Value == "中文销售报表"));
        Assert.Equal(["360000", "360000"], titleAnchor.Descendants(wp + "posOffset").Select(item => item.Value));
        Assert.Equal("2880000", titleAnchor.Element(wp + "extent")?.Attribute("cx")?.Value);
        Assert.Equal("360000", titleAnchor.Element(wp + "extent")?.Attribute("cy")?.Value);
        Assert.Contains(document.Descendants(W + "pgSz"), item => item.Attribute(W + "orient")?.Value == "landscape");
        Assert.Contains(document.Descendants(W + "type"), item => item.Attribute(W + "val")?.Value == "nextPage");
    }

    /// <summary>验证多级 ContainerObject 在 DOCX 中展开为页面绝对坐标，并保留文本、矢量、背景边框和嵌套媒体。</summary>
    [Fact]
    public async Task DocxExporterExpandsNestedContainerContentAtAbsolutePageCoordinates()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        LayoutComponent inner = new()
        {
            SourceName = "Inner",
            ComponentKind = nameof(ContainerObject),
            Bounds = new LayoutRectangle(30, 10, 40, 20),
            Content = new ContainerLayoutContent { Components =
            [
                new LayoutComponent { SourceName = "NestedImage", Bounds = new LayoutRectangle(4, 3, 12, 8), Content = new PictureLayoutContent { Source = $"data:image/png;base64,{png}" } },
            ] },
        };
        LayoutComponent outer = new()
        {
            SourceName = "Card",
            ComponentKind = nameof(ContainerObject),
            Bounds = new LayoutRectangle(10, 20, 100, 50),
            Background = "#FFEECC",
            BorderLines = ReportBorderLines.All,
            BorderColor = "#336699",
            BorderWidth = 2,
            Content = new ContainerLayoutContent { Components =
            [
                new LayoutComponent { SourceName = "CardTitle", Bounds = new LayoutRectangle(5, 6, 40, 8), Content = new TextLayoutContent { Text = "容器正文" } },
                inner,
                new LayoutComponent { SourceName = "CardShape", Bounds = new LayoutRectangle(5, 25, 20, 10), Content = new ShapeLayoutContent { Kind = ShapeKind.Ellipse, FillColor = "#DDEEFF", StrokeColor = "#123456" } },
            ] },
        };
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Width = 210, Height = 297, Bands = [new LayoutBand { Components = [outer] }] }] };

        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });

        AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        Assert.Single(archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        Assert.Contains("容器正文", string.Concat(document.Descendants(W + "t").Select(item => item.Value)), StringComparison.Ordinal);
        Assert.Equal(4, document.Descendants(wp + "anchor").Count());
        string[][] offsets = document.Descendants(wp + "anchor")
            .Select(anchor => anchor.Descendants(wp + "posOffset").Select(item => item.Value).ToArray()).ToArray();
        Assert.Contains(offsets, pair => pair.SequenceEqual(["360000", "720000"]));   // Card: 10,20 mm
        Assert.Contains(offsets, pair => pair.SequenceEqual(["540000", "936000"]));   // CardTitle: 15,26 mm
        Assert.Contains(offsets, pair => pair.SequenceEqual(["1584000", "1188000"])); // NestedImage: 44,33 mm
        Assert.Contains(offsets, pair => pair.SequenceEqual(["540000", "1620000"]));  // CardShape: 15,45 mm
        Assert.Contains(document.Descendants(a + "srgbClr"), item => item.Attribute("val")?.Value == "FFEECC");
        Assert.Contains(document.Descendants(a + "srgbClr"), item => item.Attribute("val")?.Value == "336699");
    }

    private static XDocument LoadXml(ZipArchive archive, string path)
    {
        using Stream stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }
}

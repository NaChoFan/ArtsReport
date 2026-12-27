using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Common;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Server;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>原生可编辑RTF文本框保留高亮与Run，不产生重复单元格；包Schema并不代表Office视觉验收。</summary>
public sealed class XlsxRichTextDrawingTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string Prefix = @"{\rtf1{\fonttbl\f0 Arial;}{\colortbl;\red255\green255\blue0;\red0\green0\blue255;}\f0\fs24 ";

    /// <summary>未测量逻辑行/已测量分页快照都保留字符级高亮、字体和空白；透明Run不能继承上一段底色。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeDrawingKeepsStylesAndNoDuplicateCell(bool measured)
    {
        var component = Component(Prefix + @"\highlight1 A {\b\i\ul\cf2 B}\highlight0 C\par\fs36 D}");
        var rich = (RichTextLayoutContent)component.Content!;
        if (measured) rich.MeasuredLines = [new() { Height = 8, Runs = [new() { Text = " A ", Background = "#FFFF00", FontFamily = "Arial", FontSize = 12 },
            new() { Text = "B", Background = "#FFFF00", Foreground = "#0000FF", Bold = true, Italic = true, Underline = true, FontFamily = "Arial", FontSize = 12 }, new() { Text = " C", FontSize = 12 }] },
            new() { Height = 9, Runs = [new() { Text = "D", FontSize = 18 }] }];
        var bytes = await Export(Document(component)); using ZipArchive zip = new(new MemoryStream(bytes));
        var drawing = Xml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal(2, drawing.Descendants(A + "p").Count()); Assert.Equal("FFFF00", drawing.Descendants(A + "highlight").First().Element(A + "srgbClr")!.Attribute("val")!.Value);
        var b = Assert.Single(drawing.Descendants(A + "r").Where(run => run.Element(A + "t")?.Value == "B"));
        var props = b.Element(A + "rPr")!; Assert.Equal("1", (string?)props.Attribute("b")); Assert.Equal("1", (string?)props.Attribute("i")); Assert.Equal("sng", (string?)props.Attribute("u"));
        Assert.Equal("0000FF", (string?)props.Element(A + "solidFill")!.Element(A + "srgbClr")!.Attribute("val"));
        Assert.Equal("Arial", (string?)props.Element(A + "latin")!.Attribute("typeface"));
        Assert.Null(drawing.Descendants(A + "r").Single(run => run.Element(A + "t")!.Value.Contains('C')).Element(A + "rPr")!.Element(A + "highlight"));
        Assert.Empty(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "t")); Assert.Empty(drawing.Descendants(A + "blip"));
        var body = Assert.Single(drawing.Descendants(A + "bodyPr")); Assert.Equal(measured ? "none" : "square", (string?)body.Attribute("wrap")); Assert.Equal("0", (string?)body.Attribute("lIns"));
        if (measured) Assert.Equal(new[] { "2268", "2551" }, drawing.Descendants(A + "lnSpc").Elements(A + "spcPts").Select(node => (string?)node.Attribute("val")));
        Assert.Contains("不存入原生单元格", (string?)Assert.Single(drawing.Descendants(Xdr + "cNvPr")).Attribute("descr"));
        Assert.Contains("highlight1", rich.Content);
    }

    /// <summary>富文本与普通文本有面积交集时共同进入统一绘图层，输入顺序保持，不产生文本覆盖单元格的乱序。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OverlapKeepsLayoutOrder(bool reverse)
    {
        var rich = Component(Prefix + "R}"); var plain = new LayoutComponent { Bounds = rich.Bounds, Content = new TextLayoutContent { Text = "T" } };
        var layout = Document(rich); layout.Pages[0].Bands[0].Components = reverse ? [plain, rich] : [rich, plain];
        using ZipArchive zip = new(new MemoryStream(await Export(layout)));
        Assert.Equal(reverse ? new[] { "T", "R" } : new[] { "R", "T" }, Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t").Select(node => node.Value));
        Assert.Empty(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "t"));
    }

    /// <summary>真实人工FRX在两种分页策略下每页只输出自身样式，不重复整篇RTF，全部Drawing关系通过包Schema。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FrxPagesKeepOwnHighlights(bool oldStyle)
    {
        FrxReportTemplateSerializer serializer = new(); await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-background.frx"));
        var report = await serializer.ReadAsync(input, new()); var source = (RichTextObject)report.Pages[0].Bands[0].Components[0]; source.OldBreakStyle = oldStyle;
        string original = source.Content; var engine = new ReportLayoutEngine(); var options = new ReportLayoutOptions { TextMeasurer = new SkiaReportTextMeasurer() };
        var whole = await engine.LayoutAsync(report, options); var line = ((RichTextLayoutContent)whole.Pages[0].Bands[0].Components[0].Content!).MeasuredLines![0];
        report.Pages[0].Settings.Height = line.Height + .01; var layout = await engine.LayoutAsync(report, options); Assert.Equal(2, layout.Pages.Count);
        using ZipArchive zip = new(new MemoryStream(await Export(layout)));
        for (int page = 1; page <= 2; page++)
        {
            var drawing = Xml(zip, $"xl/drawings/drawing{page}.xml"); Assert.Equal("H", Assert.Single(drawing.Descendants(A + "t")).Value);
            Assert.Equal(page == 1 ? "FFFF00" : "00FFFF", (string?)Assert.Single(drawing.Descendants(A + "highlight")).Element(A + "srgbClr")!.Attribute("val"));
            var relation = Assert.Single(Xml(zip, $"xl/worksheets/_rels/sheet{page}.xml.rels").Root!.Elements()
                .Where(node => ((string?)node.Attribute("Type"))?.EndsWith("/drawing", StringComparison.Ordinal) == true));
            Assert.Equal($"../drawings/drawing{page}.xml", (string?)relation.Attribute("Target"));
        }
        Assert.Equal(original, source.Content);
    }

    /// <summary>显式降级保持原单元格模式；文字等号和XML特殊字符不会生成公式或标记。</summary>
    [Fact]
    public async Task PlainTextAndFormulaSafetyStayExplicit()
    {
        var component = Component(Prefix + @"\highlight1 =2+2<&>}"); var bytes = await Export(Document(component));
        using (ZipArchive zip = new(new MemoryStream(bytes)))
        { Assert.Equal("=2+2<&>", Assert.Single(Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t")).Value); Assert.Empty(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "f")); }
        ((RichTextLayoutContent)component.Content!).ConvertRichText = false;
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = Document(component), FormatOptions = new XlsxExportOptions { RichTextAsDrawing = true } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using ZipArchive plain = new(new MemoryStream(result.Content)); Assert.Null(plain.GetEntry("xl/drawings/drawing1.xml"));
        Assert.Empty(Xml(plain, "xl/worksheets/sheet1.xml").Descendants(S + "f"));
        Assert.Equal("=2+2<&>", Assert.Single(Xml(plain, "xl/worksheets/sheet1.xml").Descendants(S + "t")).Value);
    }

    /// <summary>调用方伪造的快照行距/颜色/字号不能生成损坏的DrawingML。</summary>
    [Fact]
    public async Task InvalidSnapshotFailsWithoutChangingSource()
    {
        var component = Component(Prefix + "safe}"); var content = (RichTextLayoutContent)component.Content!;
        RichTextLayoutRun run = new() { Text = "safe", Background = "#FFFF00", FontSize = 12 };
        RichTextMeasuredLine line = new() { Height = double.NaN, Runs = [run] }; content.MeasuredLines = [line];
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export(Document(component)));
        line.Height = 5; run.Background = "red;bad"; await Assert.ThrowsAsync<ReportRenderingException>(() => Export(Document(component)));
        run.Background = null; run.FontSize = 5000; await Assert.ThrowsAsync<ReportRenderingException>(() => Export(Document(component)));
        Assert.Equal(Prefix + "safe}", content.Content);
    }

    /// <summary>空快照可输出空文本框，不重新解析原文；快照Run含嵌入换行则拒绝伪造的视觉行。</summary>
    [Fact]
    public async Task EmptyAndMalformedVisualRowsAreExplicit()
    {
        var component = Component(Prefix + "not displayed}"); var content = (RichTextLayoutContent)component.Content!; content.MeasuredLines = [];
        using ZipArchive zip = new(new MemoryStream(await Export(Document(component))));
        Assert.Empty(Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t"));
        content.MeasuredLines = [new() { Height = 5, Runs = [new() { Text = "not\na row" }] }];
        await Assert.ThrowsAsync<ReportRenderingException>(() => Export(Document(component)));
    }

    /// <summary>服务端与设计器策略真正传到导出器，默认模式仍诊断且模板不改写。</summary>
    [Fact]
    public async Task ServerAndDesignerExposeExplicitMode()
    {
        string template = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-background.frx"));
        ServerReportRenderRequest request = new() { TemplateFileName = "highlight.frx", TemplateContent = template, XlsxRichTextAsDrawing = true };
        ServerReportRenderService server = new();
        var result = await server.ExportXlsxAsync(request); XlsxSchemaValidationTests.AssertValid(result.Content);
        request.XlsxRichTextAsDrawing = false;
        await Assert.ThrowsAsync<ServerReportException>(() => server.ExportXlsxAsync(request));
        DesignerState state = new(); await state.OpenTemplateAsync(template, "highlight.frx");
        Assert.Equal(string.Empty, await state.ExportXlsxDataUrlAsync());
        string url = await state.ExportXlsxDataUrlAsync(false, false, true); Assert.Null(state.ErrorMessage); Assert.False(state.IsBusy); Assert.False(state.HasUnsavedChanges);
        Assert.Contains("不产生对应原生单元格值", state.StatusMessage); Assert.NotEmpty(url);
        XlsxSchemaValidationTests.AssertValid(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]));
        Assert.Equal(template, request.TemplateContent);
    }

    private static LayoutComponent Component(string rtf) => new() { Bounds = new(2, 3, 40, 20), BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom,
        Content = new RichTextLayoutContent { IsRtf = true, Content = rtf } };
    private static ReportLayoutDocument Document(LayoutComponent component) => new() { Pages = [new() { Width = 100, Height = 100, Bands = [new() { Components = [component] }] }] };
    private static XDocument Xml(ZipArchive zip, string name) { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static async Task<byte[]> Export(ReportLayoutDocument layout)
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions { RichTextAsDrawing = true, AllowFormulas = true } });
        XlsxSchemaValidationTests.AssertValid(result.Content); return result.Content;
    }
}

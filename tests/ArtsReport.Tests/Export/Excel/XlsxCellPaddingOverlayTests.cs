using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;
using ArtsReport.Server;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>显式留白的可选快照图层与原单元格类型/格式/合并/层序共同保留，不以图框代替业务原值。</summary>
public sealed class XlsxCellPaddingOverlayTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    /// <summary>二维合并仍只有一个真实数值和原格式，覆盖快照保留全部四边EMU、对齐及选择性边框。</summary>
    [Fact]
    public async Task NumericMergedCellKeepsRawValueAndPreciseInsets()
    {
        var cell = Cell(); var layout = Document(cell); var content = await Export(layout);
        using ZipArchive zip = new(new MemoryStream(content)); var sheet = Xml(zip, "xl/worksheets/sheet1.xml");
        var data = Assert.Single(sheet.Descendants(S + "c").Where(item => item.Element(S + "v") is not null));
        Assert.Equal("B2", (string?)data.Attribute("r")); Assert.Equal("1234.5", data.Element(S + "v")!.Value);
        Assert.Contains(sheet.Descendants(S + "mergeCell"), item => (string?)item.Attribute("ref") == "B2:C3");
        var styles = Xml(zip, "xl/styles.xml"); Assert.Contains(styles.Descendants(S + "numFmt"), item => (string?)item.Attribute("formatCode") == "0.00");
        var drawing = Xml(zip, "xl/drawings/drawing1.xml"); var body = Assert.Single(drawing.Descendants(A + "bodyPr"));
        Assert.Equal("36000", (string?)body.Attribute("lIns")); Assert.Equal("72000", (string?)body.Attribute("tIns"));
        Assert.Equal("108000", (string?)body.Attribute("rIns")); Assert.Equal("144000", (string?)body.Attribute("bIns"));
        Assert.Equal("b", (string?)body.Attribute("anchor")); Assert.Equal("none", (string?)body.Attribute("wrap"));
        Assert.Equal("1234.50", Assert.Single(drawing.Descendants(A + "t")).Value);
        Assert.Contains("B2", (string?)Assert.Single(drawing.Descendants(Xdr + "cNvPr")).Attribute("descr"));
        Assert.Equal("r", (string?)Assert.Single(drawing.Descendants(A + "pPr")).Attribute("algn"));
        Assert.Equal(2, drawing.Descendants(A + "path").Count(path => (string?)path.Attribute("stroke") == "1"));
        Assert.Equal("FFFFFF", (string?)drawing.Descendants(Xdr + "spPr").Single().Element(A + "solidFill")!.Element(A + "srgbClr")!.Attribute("val"));
        Assert.Equal(1234.5, cell.NumericValue); Assert.Equal(1, cell.Padding!.Left);
    }

    /// <summary>文本001和等号文本保持原生文本单元格，AllowFormulas也不能越过PreserveText边界。</summary>
    [Theory]
    [InlineData("001")] [InlineData("=2+2")]
    public async Task OverlayDoesNotTurnTextIntoNumbersOrFormulas(string text)
    {
        var cell = Cell(); cell.Text = text; cell.NumericValue = null; cell.PreserveText = true; cell.Padding = new();
        var content = await Export(Document(cell)); using ZipArchive zip = new(new MemoryStream(content));
        var sheet = Xml(zip, "xl/worksheets/sheet1.xml"); Assert.Empty(sheet.Descendants(S + "f"));
        var original = Assert.Single(sheet.Descendants(S + "c").Where(item => item.Descendants(S + "t").Any(value => value.Value == text)));
        Assert.Equal("inlineStr", (string?)original.Attribute("t"));
        var drawing = Xml(zip, "xl/drawings/drawing1.xml"); Assert.Equal(text, Assert.Single(drawing.Descendants(A + "t")).Value);
        Assert.Equal("0", (string?)Assert.Single(drawing.Descendants(A + "bodyPr")).Attribute("lIns"));
    }

    /// <summary>日期与完整时长仍存储Excel序列值，不因文本框显示快照丢失可计算类型。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task StructuredDateAndTimeStayInOriginalCells(bool time)
    {
        var cell = Cell(); cell.NumericValue = null;
        if (time) { cell.TimeSpanValue = TimeSpan.FromHours(27); cell.Text = "27:00"; cell.FormatString = "[h]:mm"; }
        else { cell.DateTimeValue = new DateTime(2026, 10, 15); cell.Text = "2026-10-15"; cell.FormatString = "yyyy-mm-dd"; }
        var content = await Export(Document(cell)); using ZipArchive zip = new(new MemoryStream(content));
        var data = Assert.Single(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Where(item => item.Element(S + "v") is not null));
        Assert.Equal(time ? 27d / 24 : new DateTime(2026, 10, 15).ToOADate(), double.Parse(data.Element(S + "v")!.Value, CultureInfo.InvariantCulture), 8);
        Assert.Equal(cell.Text, Assert.Single(Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t")).Value);
    }

    /// <summary>叠在留白表格上的普通文本进入同一Drawing层，不能覆盖底层业务单元格。</summary>
    [Fact]
    public async Task OverlappingTextKeepsRawValueAndDrawingOrder()
    {
        var document = Document(Cell()); document.Pages[0].Bands[0].Components.Add(new()
        { Bounds = new(10, 10, 40, 30), Content = new TextLayoutContent { Text = "on top" } });
        var bytes = await Export(document); using ZipArchive zip = new(new MemoryStream(bytes));
        Assert.Equal("1234.5", Assert.Single(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        Assert.Equal(new[] { "1234.50", "on top" }, Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t").Select(text => text.Value));
    }

    /// <summary>留白挤满时显示层清空但原值仍保存；EMU越界明确拒绝，不允许转换成负值。</summary>
    [Fact]
    public async Task EmptyContentAndInsetLimitsAreExplicit()
    {
        var cell = Cell(); cell.Padding!.Left = 100; var bytes = await Export(Document(cell));
        using ZipArchive zip = new(new MemoryStream(bytes)); Assert.Equal(string.Empty, Assert.Single(Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t")).Value);
        Assert.Equal("1234.5", Assert.Single(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        cell.Padding.Left = 60000; await Assert.ThrowsAsync<ReportRenderingException>(() => Export(Document(cell)));
    }

    /// <summary>未选择模式继续拒绝，非法枚举不静默当作已授权快照。</summary>
    [Fact]
    public async Task PaddingRequiresValidExplicitMode()
    {
        var layout = Document(Cell());
        await Assert.ThrowsAsync<ReportRenderingException>(() => new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout,
            FormatOptions = new XlsxExportOptions { CellPaddingMode = (XlsxCellPaddingMode)99 } }));
    }

    /// <summary>每页均声明绘图部件与关系，不能只让第一页有可用留白快照。</summary>
    [Fact]
    public async Task MultiplePagesKeepIndependentDrawingParts()
    {
        var layout = Document(Cell()); layout.Pages.Add(Document(Cell()).Pages[0]); var bytes = await Export(layout);
        using ZipArchive zip = new(new MemoryStream(bytes));
        for (int page = 1; page <= 2; page++)
        {
            Assert.NotNull(zip.GetEntry($"xl/drawings/drawing{page}.xml"));
            Assert.Single(Xml(zip, $"xl/worksheets/sheet{page}.xml").Descendants(S + "drawing"));
            var relations = Xml(zip, $"xl/worksheets/_rels/sheet{page}.xml.rels");
            Assert.Contains(relations.Root!.Elements(), item => (string?)item.Attribute("Target") == $"../drawings/drawing{page}.xml");
        }
    }

    /// <summary>服务端策略按请求显式授权，不污染后续默认请求，也不开放公式执行权限。</summary>
    [Fact]
    public async Task ServerOptInIsRequestScopedAndFormulaSafe()
    {
        ServerReportRenderService server = new(); ServerReportRenderRequest request = new() { TemplateFileName = "padding.frx", XlsxCellPaddingOverlay = true,
            TemplateContent = "<Report><ReportPage><ReportTitleBand><TableObject Width='75.6'><TableRow Height='37.8'><TableCell Text='=2+2' AllowExpressions='false' Padding='0,0,0,0'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>" };
        var output = await server.ExportXlsxAsync(request); XlsxSchemaValidationTests.AssertValid(output.Content);
        using ZipArchive zip = new(new MemoryStream(output.Content)); Assert.Empty(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "f"));
        Assert.Equal("=2+2", Assert.Single(Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t")).Value);
        request.XlsxCellPaddingOverlay = false;
        var error = await Assert.ThrowsAsync<ServerReportException>(() => server.ExportXlsxAsync(request)); Assert.Contains("XLSX", error.Message);
    }

    /// <summary>设计器旧入口继续拒绝；显式新入口可导出并提示快照限制，不改写模板原文或留白。</summary>
    [Fact]
    public async Task DesignerOptInKeepsTemplateAndExplainsSnapshot()
    {
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var cell = table.Rows[0].Cells[0]; cell.Padding = new(); cell.AllowExpressions = false; cell.Text = "=2+2";
        Assert.Equal(string.Empty, await state.ExportXlsxDataUrlAsync());
        string url = await state.ExportXlsxDataUrlAsync(false, true); Assert.Null(state.ErrorMessage); Assert.Contains("快照", state.StatusMessage);
        Assert.Equal("=2+2", cell.Text); Assert.Equal(0, cell.Padding.Left);
        byte[] bytes = Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]); XlsxSchemaValidationTests.AssertValid(bytes);
        using ZipArchive zip = new(new MemoryStream(bytes)); Assert.Empty(Xml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "f"));
        Assert.Contains(Xml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t"), item => item.Value == "=2+2");
    }

    private static TableLayoutCell Cell() => new() { Text = "1234.50", NumericValue = 1234.5, FormatString = "0.00", WordWrap = false,
        ColumnSpan = 2, RowSpan = 2, Padding = new() { Left = 1, Top = 2, Right = 3, Bottom = 4 },
        HorizontalAlignment = TextHorizontalAlignment.Right, VerticalAlignment = TextVerticalAlignment.Bottom,
        BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom };
    private static ReportLayoutDocument Document(TableLayoutCell cell) => new() { Pages = [new() { Width = 80, Height = 70, Bands = [new() { Components = [new()
    { Bounds = new(10, 10, 40, 30), Content = new TableLayoutContent { ColumnWidths = [20, 20], Rows = [new() { Height = 15, Cells = [cell] }, new() { Height = 15 }] } }] }] }] };
    private static async Task<byte[]> Export(ReportLayoutDocument layout)
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout,
            FormatOptions = new XlsxExportOptions { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay, AllowFormulas = true } });
        XlsxSchemaValidationTests.AssertValid(result.Content); return result.Content;
    }
    private static XDocument Xml(ZipArchive zip, string name) { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
}

using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Export.Excel;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>验证每个输出工作表独立冻结、统一策略回退及逐表无效配置的原子拒绝。</summary>
public sealed class XlsxWorksheetFreezePaneTests
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>按输出序号匹配覆盖，未命中表回退统一策略；逻辑页码不能误作工作表键。</summary>
    [Fact]
    public async Task OutputWorksheetNumbersSelectIndependentPanes()
    {
        ReportLayoutDocument layout = new() { Pages = [HeaderPage(), HeaderPage(), new()] };
        layout.Pages[0].PageNumber = 9; layout.Pages[1].PageNumber = 9;
        XlsxExportOptions options = new() { FrozenRowCount = 2, FrozenColumnCount = 3,
            WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions>
            { [1] = new() { FrozenRowCount = 0, FrozenColumnCount = 1 }, [2] = new() { FrozenRowCount = 0, FrozenColumnCount = 0 } } };
        byte[] workbook = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = options })).Content;
        XlsxSchemaValidationTests.AssertValid(workbook);
        Assert.Equal("B1", ReadPane(workbook, 1)?.Attribute("topLeftCell")?.Value);
        Assert.Equal("topRight", ReadPane(workbook, 1)?.Attribute("activePane")?.Value);
        Assert.Null(ReadPane(workbook, 2));
        Assert.Equal("D3", ReadPane(workbook, 3)?.Attribute("topLeftCell")?.Value);
    }

    /// <summary>逐表条目的null恢复该表本身默认值，不从工作簿显式计数或前一表继承。</summary>
    [Fact]
    public async Task NullOverrideRestoresWorksheetAutomaticHeader()
    {
        ReportLayoutDocument layout = new() { Pages = [HeaderPage(), new()] };
        XlsxExportOptions options = new() { FrozenRowCount = 5, FrozenColumnCount = 5,
            WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions> { [1] = new(), [2] = new() } };
        byte[] workbook = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = options })).Content;
        XlsxSchemaValidationTests.AssertValid(workbook);
        XElement first = ReadPane(workbook, 1)!;
        Assert.Equal("A2", first.Attribute("topLeftCell")?.Value); Assert.Null(first.Attribute("xSplit"));
        Assert.Null(ReadPane(workbook, 2));
    }

    /// <summary>无页面文档仍有兜底工作表1，可通过同一逐表配置指定双轴冻结。</summary>
    [Fact]
    public async Task EmptyDocumentAcceptsWorksheetOneOverride()
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new(),
            FormatOptions = new XlsxExportOptions { WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions>
            { [1] = new() { FrozenRowCount = 2, FrozenColumnCount = 26 } } } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        Assert.Equal("AA3", ReadPane(result.Content, 1)?.Attribute("topLeftCell")?.Value);
    }

    /// <summary>空覆盖集合不改变第一轮统一策略的产物。</summary>
    [Fact]
    public async Task EmptyMapKeepsUniformStrategy()
    {
        XlsxReportExporter exporter = new(); ReportLayoutDocument layout = new() { Pages = [HeaderPage()] };
        var uniform = await exporter.RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions { FrozenRowCount = 2, FrozenColumnCount = 2 } });
        var empty = await exporter.RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions
        { FrozenRowCount = 2, FrozenColumnCount = 2, WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions>() } });
        Assert.Equal(ReadPane(uniform.Content, 1)?.ToString(), ReadPane(empty.Content, 1)?.ToString());
    }

    /// <summary>超界或零/负输出序号不能静默忽略，空值条目同样拒绝，流保持原字节。</summary>
    /// <param name="number">无效的一基序号，或有意传空条目的有效序号。</param>
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(2)] [InlineData(int.MaxValue)] [InlineData(1)]
    public async Task InvalidWorksheetEntryPreservesOutput(int number)
    {
        using Report report = await PreparedReportAsync(); using MemoryStream output = new(); output.WriteByte(42);
        XlsxExportOptions options = new() { WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions>
        { [number] = number == 1 ? null! : new() { FrozenRowCount = 1 } } };
        ArgumentException error = await Assert.ThrowsAnyAsync<ArgumentException>(() => report.ExportAsync(RenderFormat.Xlsx, output, options, default));
        Assert.Equal("WorksheetFreezePanes", error.ParamName); Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>所有逐表计数在写出前验证，异常参数包含准确的工作表和轴，不向调用方返回部分工作簿。</summary>
    /// <param name="rows">要校验的行数。</param>
    /// <param name="columns">要校验的列数。</param>
    /// <param name="parameter">预期异常参数路径。</param>
    [Theory]
    [InlineData(-1, 0, "WorksheetFreezePanes[1].FrozenRowCount")]
    [InlineData(1048576, 0, "WorksheetFreezePanes[1].FrozenRowCount")]
    [InlineData(0, -1, "WorksheetFreezePanes[1].FrozenColumnCount")]
    [InlineData(0, 16384, "WorksheetFreezePanes[1].FrozenColumnCount")]
    public async Task InvalidOverrideCountsPreserveOutput(int rows, int columns, string parameter)
    {
        using Report report = await PreparedReportAsync(); using MemoryStream output = new(); output.WriteByte(42);
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.ExportAsync(RenderFormat.Xlsx, output,
            new XlsxExportOptions { WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions> { [1] = new() { FrozenRowCount = rows, FrozenColumnCount = columns } } }, default));
        Assert.Equal(parameter, error.ParamName); Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>正式准备结果入口只消费本次逐表配置，后续旧调用恢复自动策略且复用同一快照。</summary>
    [Fact]
    public async Task ReportPreparedEntryDoesNotRetainOverrides()
    {
        using Report report = await PreparedReportAsync(); var snapshot = report.PreparedPages;
        var configured = await report.RenderPreparedAsync(RenderFormat.Xlsx, new XlsxExportOptions
        { WorksheetFreezePanes = new Dictionary<int, XlsxFreezePaneOptions> { [1] = new() { FrozenColumnCount = 2 } } }, default);
        XlsxSchemaValidationTests.AssertValid(configured.Content); Assert.Equal("C1", ReadPane(configured.Content, 1)?.Attribute("topLeftCell")?.Value);
        Assert.Null(ReadPane((await report.RenderPreparedAsync(RenderFormat.Xlsx, default)).Content, 1)); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>构造一个顶部原生表头，不依赖外部文件、数据或图形运行时。</summary>
    /// <returns>自动冻结一行的合成页面。</returns>
    private static ReportLayoutPage HeaderPage() => new() { Bands = [new() { Components = [new()
    { Bounds = new(0, 0, 30, 16), Content = new TableLayoutContent { Rows = [new() { Height = 8, Cells = [new() { Text = "头" }] },
        new() { Height = 8, Cells = [new() { Text = "值" }] }] } }] }] };

    /// <summary>读取实际工作簿中指定工作表的窗格；没有冻结时返回null。</summary>
    /// <param name="workbook">完整ZIP字节。</param>
    /// <param name="number">一基工作表序号。</param>
    /// <returns>唯一窗格元素或null。</returns>
    private static XElement? ReadPane(byte[] workbook, int number)
    {
        using MemoryStream input = new(workbook); using ZipArchive archive = new(input, ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry($"xl/worksheets/sheet{number}.xml")!.Open(); return XDocument.Load(xml).Descendants(Spreadsheet + "pane").SingleOrDefault();
    }

    /// <summary>经正式FPX入口加载无表头快照，用于验证逐表策略透传与流保旧。</summary>
    /// <returns>调用方负责释放的报表。</returns>
    private static async Task<Report> PreparedReportAsync()
    {
        Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><TextObject Text='合成'/></DataBand></ReportPage></pages></preparedreport>"));
        await report.LoadPreparedAsync(input); return report;
    }
}

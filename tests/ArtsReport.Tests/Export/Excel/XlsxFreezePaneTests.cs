using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Export.Excel;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>验证正式 XLSX 产物中的冻结轴、原生网格计数、默认策略与业务导出入口。</summary>
public sealed class XlsxFreezePaneTests
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>显式计数独立控制两轴；超出已用区域也不截断，最大计数仍留下有效的滚动起点。</summary>
    /// <param name="rows">顶部原生行数；null 使用自动表头。</param>
    /// <param name="columns">左侧原生列数；null 不冻结列。</param>
    /// <param name="cell">滚动区域左上角；null 表示没有冻结。</param>
    /// <param name="paneName">滚动区域名称；null 表示没有冻结。</param>
    [Theory]
    [InlineData(2, 3, "D3", "bottomRight")]
    [InlineData(1, 0, "A2", "bottomLeft")]
    [InlineData(0, 2, "C1", "topRight")]
    [InlineData(0, 0, null, null)]
    [InlineData(null, 1, "B4", "bottomRight")]
    [InlineData(null, null, "A4", "bottomLeft")]
    [InlineData(0, null, null, null)]
    [InlineData(2, 26, "AA3", "bottomRight")]
    [InlineData(20, 30, "AE21", "bottomRight")]
    [InlineData(1048575, 16383, "XFD1048576", "bottomRight")]
    public async Task WritesIndependentFreezeAxes(int? rows, int? columns, string? cell, string? paneName)
    {
        ReportLayoutDocument layout = CreateLayout();
        XlsxReportExporter exporter = new();
        RenderResult baseline = await exporter.RenderAsync(new() { LayoutDocument = layout });
        RenderResult result = await exporter.RenderAsync(new() { LayoutDocument = layout,
            FormatOptions = new XlsxExportOptions { FrozenRowCount = rows, FrozenColumnCount = columns } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        XDocument sheet = ReadSheet(result.Content);
        Assert.Equal(ReadSheet(baseline.Content).Descendants(Spreadsheet + "sheetData").Single().ToString(),
            sheet.Descendants(Spreadsheet + "sheetData").Single().ToString());
        if (cell is null)
        {
            Assert.Empty(sheet.Descendants(Spreadsheet + "pane"));
            Assert.Empty(sheet.Descendants(Spreadsheet + "selection"));
            return;
        }
        XElement pane = Assert.Single(sheet.Descendants(Spreadsheet + "pane"));
        int actualRows = rows ?? 3, actualColumns = columns ?? 0;
        Assert.Equal(actualRows > 0 ? actualRows.ToString() : null, pane.Attribute("ySplit")?.Value);
        Assert.Equal(actualColumns > 0 ? actualColumns.ToString() : null, pane.Attribute("xSplit")?.Value);
        Assert.Equal(cell, pane.Attribute("topLeftCell")?.Value);
        Assert.Equal(paneName, pane.Attribute("activePane")?.Value);
        Assert.Equal("frozen", pane.Attribute("state")?.Value);
        if (rows.HasValue || columns.HasValue)
        {
            XElement selection = Assert.Single(sheet.Descendants(Spreadsheet + "selection"));
            Assert.Equal(paneName, selection.Attribute("pane")?.Value);
            Assert.Equal(cell, selection.Attribute("activeCell")?.Value);
            Assert.Equal(cell, selection.Attribute("sqref")?.Value);
        }
    }

    /// <summary>每页生成独立工作表，统一显式配置同样适用于空页；空文档的兜底表也保留配置。</summary>
    /// <param name="emptyDocument">是否使用无页面文档。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppliesToEveryWorksheetIncludingEmpty(bool emptyDocument)
    {
        ReportLayoutDocument layout = emptyDocument ? new() : CreateLayout();
        if (!emptyDocument) layout.Pages.Add(new());
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout,
            FormatOptions = new XlsxExportOptions { FrozenRowCount = 2, FrozenColumnCount = 1 } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        for (int index = 1; index <= (emptyDocument ? 1 : 2); index++)
        {
            XElement pane = Assert.Single(ReadSheet(result.Content, index).Descendants(Spreadsheet + "pane"));
            Assert.Equal("B3", pane.Attribute("topLeftCell")?.Value);
            Assert.Equal("bottomRight", pane.Attribute("activePane")?.Value);
        }
    }

    /// <summary>旧调用继续逐页自动识别顶部表头，空页不从上一页继承冻结状态。</summary>
    [Fact]
    public async Task DefaultAutoHeaderRemainsPerWorksheet()
    {
        ReportLayoutDocument layout = CreateLayout(); layout.Pages.Add(new());
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        Assert.Equal("A4", Assert.Single(ReadSheet(result.Content).Descendants(Spreadsheet + "pane")).Attribute("topLeftCell")?.Value);
        Assert.Empty(ReadSheet(result.Content, 2).Descendants(Spreadsheet + "pane"));
    }

    /// <summary>非法计数在渲染写出前拒绝；宿主流原字节与准备快照不变。</summary>
    /// <param name="rows">非法行数或合法的零。</param>
    /// <param name="columns">非法列数或合法的零。</param>
    /// <param name="parameter">应报告的选项属性名称。</param>
    [Theory]
    [InlineData(-1, 0, "FrozenRowCount")]
    [InlineData(1048576, 0, "FrozenRowCount")]
    [InlineData(0, -1, "FrozenColumnCount")]
    [InlineData(0, 16384, "FrozenColumnCount")]
    [InlineData(int.MaxValue, int.MaxValue, "FrozenRowCount")]
    public async Task InvalidCountsPreserveStreamAndPreparedSnapshot(int rows, int columns, string parameter)
    {
        using Report report = await LoadPreparedReportAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); output.WriteByte(42);
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.ExportAsync(RenderFormat.Xlsx, output,
            new XlsxExportOptions { FrozenRowCount = rows, FrozenColumnCount = columns }, default));
        Assert.Equal(parameter, error.ParamName);
        Assert.Equal(new byte[] { 42 }, output.ToArray());
        Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>正式 RenderPrepared/Export 入口传递单次选项；后续旧入口不继承冻结配置。</summary>
    [Fact]
    public async Task FormalReportEntriesKeepOptionsPerCall()
    {
        using Report report = await LoadPreparedReportAsync(); var snapshot = report.PreparedPages;
        XlsxExportOptions options = new() { FrozenRowCount = 2, FrozenColumnCount = 2 };
        RenderResult result = await report.RenderPreparedAsync(RenderFormat.Xlsx, options, default);
        XlsxSchemaValidationTests.AssertValid(result.Content);
        Assert.Equal("C3", Assert.Single(ReadSheet(result.Content).Descendants(Spreadsheet + "pane")).Attribute("topLeftCell")?.Value);
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Xlsx, output, options, default);
        Assert.Equal(ReadSheet(result.Content).ToString(), ReadSheet(output.ToArray()).ToString());
        RenderResult oldEntry = await report.RenderPreparedAsync(RenderFormat.Xlsx, default);
        Assert.Empty(ReadSheet(oldEntry.Content).Descendants(Spreadsheet + "pane"));
        Assert.Same(snapshot, report.PreparedPages);
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        using MemoryStream untouched = new(); untouched.WriteByte(42);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.ExportAsync(RenderFormat.Xlsx, untouched, options, canceled.Token));
        Assert.Equal(new byte[] { 42 }, untouched.ToArray());
    }

    /// <summary>正式文件出口先完成选项校验再原子提交，非法计数保留旧文件，成功文件按同一冻结规则回读。</summary>
    [Fact]
    public async Task FileExportPreservesFailureAndWritesFrozenWorkbook()
    {
        using Report report = await LoadPreparedReportAsync();
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-freeze-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old");
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.ExportAsync(RenderFormat.Xlsx, path,
                new XlsxExportOptions { FrozenColumnCount = -1 }, default));
            Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
            await report.ExportAsync(RenderFormat.Xlsx, path, new XlsxExportOptions { FrozenRowCount = 2, FrozenColumnCount = 3 }, default);
            byte[] actualFile = await File.ReadAllBytesAsync(path);
            XlsxSchemaValidationTests.AssertValid(actualFile);
            Assert.Equal("D3", Assert.Single(ReadSheet(actualFile).Descendants(Spreadsheet + "pane")).Attribute("topLeftCell")?.Value);
        }
        finally { File.Delete(path); }
    }

    /// <summary>构造旁注切分表头的原生网格；一行逻辑表头对应前三个工作表行。</summary>
    /// <returns>仅含合成文字的布局。</returns>
    private static ReportLayoutDocument CreateLayout() => new() { Pages = [new() { Bands = [new() { Components = [
        new() { Bounds = new(0, 0, 50, 16), Content = new TableLayoutContent { Rows = [
            new() { Height = 8, Cells = [new() { Text = "表头" }] },
            new() { Height = 8, Cells = [new() { Text = "数据" }] }] } },
        new() { Bounds = new(60, 2, 10, 2), Content = new TextLayoutContent { Text = "旁注" } }
    ] }] }] };

    /// <summary>从实际 ZIP 读取指定工作表 XML，禁止用内存中的内部冻结状态代替产物。</summary>
    /// <param name="content">完整工作簿字节。</param>
    /// <param name="number">一基工作表序号。</param>
    /// <returns>工作表 XML。</returns>
    private static XDocument ReadSheet(byte[] content, int number = 1)
    {
        using MemoryStream stream = new(content); using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream sheet = archive.GetEntry($"xl/worksheets/sheet{number}.xml")!.Open(); return XDocument.Load(sheet);
    }

    /// <summary>通过真实准备文件入口创建没有表头的快照，不依赖模板、脚本或外部数据。</summary>
    /// <returns>调用方负责释放的报表。</returns>
    private static async Task<Report> LoadPreparedReportAsync()
    {
        Report report = new();
        using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><TextObject Text='合成'/></DataBand></ReportPage></pages></preparedreport>"));
        await report.LoadPreparedAsync(input); return report;
    }
}

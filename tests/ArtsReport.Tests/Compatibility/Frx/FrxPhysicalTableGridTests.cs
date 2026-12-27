using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>原生FRX每物理列均保存格，与产品可见紧凑网格间的无损转换。</summary>
public sealed class FrxPhysicalTableGridTests
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-grid.frx"));

    /// <summary>覆盖格不挤占可见逻辑列，不参与布局表达式执行。</summary>
    [Fact]
    public async Task NativeGridKeepsVisibleColumnsAndHiddenPayload()
    {
        var report = await Read(); var table = Table(report);
        Assert.Equal(new[] { 2, 2, 2 }, table.Rows.Select(row => row.Cells.Count));
        Assert.Equal("vertical", table.Rows[0].Cells[1].Text);
        Assert.Equal("[Fields.Hidden]", Assert.Single(table.Rows[0].CoveredCells).Cell.Expression);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => throw new InvalidOperationException("覆盖格不能求值") });
        var content = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands[0].Components).Content);
        Assert.Equal(new[] { "wide", "vertical" }, content.Rows[0].Cells.Select(cell => cell.Text));
    }

    /// <summary>三种模板格式保留覆盖格，最终FRX恢复每行完整物理格而不是紧凑错列。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task RoundTripRetainsCoveredData(int format)
    {
        var report = await Read(); IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream buffer = new(); await serializer.WriteAsync(report, buffer, new()); buffer.Position = 0;
        report = await serializer.ReadAsync(buffer, new());
        using MemoryStream frx = new(); await new FrxReportTemplateSerializer().WriteAsync(report, frx, new()); frx.Position = 0;
        var xml = XDocument.Load(frx); var rows = xml.Descendants("TableRow").ToArray();
        Assert.All(rows, row => Assert.Equal(3, row.Elements("TableCell").Count()));
        Assert.Equal("[Fields.Hidden]", (string?)rows[0].Elements("TableCell").ElementAt(1).Attribute("Text"));
        frx.Position = 0; report = await new FrxReportTemplateSerializer().ReadAsync(frx, new());
        Assert.Equal("#ff0000", Table(report).Rows[0].CoveredCells[0].Cell.Background);
        Assert.Equal(2, Table(report).Rows[0].Cells.Count);
    }

    /// <summary>拆分恢复覆盖格正文格式，撤销重新隐藏而不丢数据。</summary>
    [Fact]
    public async Task SplitRestoresHiddenCellAndUndoPreservesIt()
    {
        var report = await Read(); DesignerState state = new(); var table = Table(report);
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table); state.SelectTableCell(table, table.Rows[0].Cells[0]);
        Assert.True(state.SplitSelectedTableCell()); Assert.Equal(3, table.Rows[0].Cells.Count); Assert.Empty(table.Rows[0].CoveredCells);
        Assert.Equal("[Fields.Hidden]", table.Rows[0].Cells[1].Expression);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(2, table.Rows[0].Cells.Count); Assert.Single(table.Rows[0].CoveredCells);
    }

    /// <summary>增删列同时移动覆盖格地址，不能在保存或拆分时恢复到错误物理列。</summary>
    [Fact]
    public async Task ColumnEditsMoveCoveredCoordinates()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new();
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.InsertTableColumn(table, 1); Assert.Equal(2, table.Rows[0].CoveredCells[0].Column);
        state.RemoveTableColumn(table, 1); Assert.Equal(1, table.Rows[0].CoveredCells[0].Column);
        using MemoryStream output = new(); await new FrxReportTemplateSerializer().WriteAsync(state.Report, output, new());
        output.Position = 0; var loaded = await new FrxReportTemplateSerializer().ReadAsync(output, new());
        Assert.Equal("[Fields.Hidden]", Table(loaded).Rows[0].CoveredCells[0].Cell.Expression);
    }

    /// <summary>删除跨行起始行时，搬下来的可见锚点替换同位置的旧覆盖格，不能造成重复地址。</summary>
    [Fact]
    public async Task RemovingAnchorRowMovesVisibleSpanWithoutDuplicatePlaceholder()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new();
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.RemoveTableRow(table, table.Rows[0]); Assert.Empty(table.Rows[0].CoveredCells);
        Assert.Equal("vertical", table.Rows[0].Cells[2].Text); Assert.Equal(2, table.Rows[0].Cells[2].RowSpan);
        using MemoryStream output = new(); await new FrxReportTemplateSerializer().WriteAsync(state.Report, output, new());
        output.Position = 0; report = await new FrxReportTemplateSerializer().ReadAsync(output, new());
        Assert.Equal(3, Table(report).Rows[0].Cells.Count); Assert.Single(Table(report).Rows[1].CoveredCells);
    }

    /// <summary>跨行拆分在各自原行恢复覆盖文字，不能复制锚点正文来填满矩形。</summary>
    [Fact]
    public async Task VerticalSplitRestoresEachRowPayload()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new();
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table); state.SelectTableCell(table, table.Rows[0].Cells[1]);
        Assert.True(state.SplitSelectedTableCell());
        Assert.Equal("covered2", table.Rows[1].Cells[2].Text); Assert.Equal("covered3", table.Rows[2].Cells[2].Text);
        Assert.All(table.Rows.Skip(1), row => Assert.Empty(row.CoveredCells));
    }

    /// <summary>原生网格的重叠/越界合并明确拒绝，不把错误跨度吞为覆盖格。</summary>
    [Theory]
    [InlineData("Text=\"wide\" ColSpan=\"2\"", "Text=\"wide\" ColSpan=\"4\"")]
    [InlineData("Text=\"vertical\" RowSpan=\"3\"", "Text=\"vertical\" RowSpan=\"4\"")]
    [InlineData("Text=\"a\"", "Text=\"a\" ColSpan=\"3\"")]
    public async Task InvalidNativeSpansFailExplicitly(string before, string after)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source.Replace(before, after, StringComparison.Ordinal)));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
    }

    /// <summary>隐藏地址与可见格冲突时不能静默覆盖正文或导出一个改变含义的FRX。</summary>
    [Fact]
    public async Task StaleCoveredMetadataRejectsWrite()
    {
        var report = await Read(); Table(report).Rows[0].CoveredCells.Add(new() { Column = 0, Cell = new() { Text = "collision" } });
        using MemoryStream output = new();
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().WriteAsync(report, output, new()));
    }

    /// <summary>真实HTML及XLSX包只包含可见正文和两处合并，不能把覆盖文字/表达式泄漏为数据单元格。</summary>
    [Fact]
    public async Task HtmlAndExcelExportOnlyVisibleGrid()
    {
        var report = await Read();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => throw new InvalidOperationException("覆盖格不能求值") });
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string markup = Encoding.UTF8.GetString(html.Content);
        Assert.Contains("wide", markup); Assert.Contains("vertical", markup); Assert.DoesNotContain("covered2", markup); Assert.DoesNotContain("Fields.Hidden", markup);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
        using MemoryStream buffer = new(output.Content); using ZipArchive archive = new(buffer, ZipArchiveMode.Read);
        var sheet = archive.Entries.First(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
        using var sheetStream = sheet.Open(); var xml = XDocument.Load(sheetStream);
        Assert.Equal(2, xml.Descendants().Count(element => element.Name.LocalName == "mergeCell"));
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using StreamReader reader = new(entry.Open()); string content = await reader.ReadToEndAsync();
            Assert.DoesNotContain("Fields.Hidden", content); Assert.DoesNotContain("covered2", content); Assert.DoesNotContain("covered3", content);
        }
    }

    private static TableObject Table(ReportDocument report) => Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
    private static async Task<ReportDocument> Read()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new());
    }
}

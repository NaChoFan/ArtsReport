using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>普通表运行表达式错误定位模板物理单元格，不冒充分页后业务行号，不按同值副本猜归属。</summary>
public sealed class DesignerRuntimeCellIssueTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";

    private static (DesignerState State, TableObject Table, TableCell Cell) Create(bool nested = false, bool header = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear();
        var page = state.Report.Pages[0]; page.Bands.Clear();
        TableCell bad = new() { Expression = header ? null : "UnsupportedRuntime(1)", Text = header ? "标题[UnsupportedRuntime(1)]" : "" };
        TableObject table = new() { Name = "RuntimeTable", Width = 60, Height = 16, HeaderRowCount = 1, RepeatHeader = true,
            Columns = [new() { Width = 30 }, new() { Width = 30 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "标题" }, header ? bad : new() { Text = "正常" }] },
                new() { Height = 8, Cells = [new() { Text = "值" }, header ? new() { Text = "正常" } : bad] }] };
        ReportBand band = new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 25 };
        if (nested) band.Components.Add(new ContainerObject { Name = "Box", Width = 80, Height = 22, Components = [table] });
        else band.Components.Add(table);
        page.Bands.Add(band); state.SelectBand(band);
        return (state, table, bad);
    }

    /// <summary>七种正式布局入口失败时问题都定位第2行第2列，选择实际表及单元格，保存点保持纯模板。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task FailedCellLocatesPhysicalRowColumn(string format)
    {
        var (state, table, cell) = Create(); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("RuntimeTable/行2/列2/运行时表达式", issue.Path);
        state.SelectReport(); state.SelectValidationIssue(issue);
        Assert.Same(table, state.SelectedComponent); Assert.Same(cell, state.SelectedTableCell);
        Assert.Equal(1, state.SelectedTableRowIndex); Assert.Equal(1, state.SelectedTableColumnIndex);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        Assert.DoesNotContain("UnsupportedRuntime", issue.Message);
    }

    /// <summary>嵌套表仍保留表格精确目标；表头内嵌文字与正文显式表达式都按源单元格定位。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task NestedTableAndHeaderKeepCellTarget(bool header)
    {
        var (state, table, cell) = Create(nested: true, header: header);
        await state.PreviewHtmlAsync();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains(header ? "行1/列2" : "行2/列2", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(table, state.SelectedComponent); Assert.Same(cell, state.SelectedTableCell);
    }

    /// <summary>直接替换同外观单元格后，旧定位不能选到副本；正式编辑MarkChanged也清旧运行问题。</summary>
    [Fact]
    public async Task ReplacedCellCannotBorrowOldTarget()
    {
        var (state, table, _) = Create(); await state.PreviewHtmlAsync();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        table.Rows[1].Cells[1] = new() { Expression = "UnsupportedRuntime(1)" };
        state.SelectReport(); state.SelectValidationIssue(issue);
        Assert.Null(state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>同一Cell对象被两个表引用时，按实际失败的表归属，不因第一次出现而错误定位已成功的前表。</summary>
    [Fact]
    public async Task SharedCellReferenceUsesFailingTableOwner()
    {
        DesignerState state = new(); state.Report.DataSources.Clear();
        foreach (string name in new[] { "A", "B" }) state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        var page = state.Report.Pages[0]; page.Bands.Clear();
        TableCell shared = new() { Expression = "[Fields.Flag] && true" }; List<TableObject> tables = [];
        foreach (string name in new[] { "A", "B" })
        {
            TableObject table = new() { Name = "Table" + name, Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [shared] }] };
            tables.Add(table); page.Bands.Add(new() { Name = "Data" + name, Kind = ReportBandKind.Data, DataSourceName = name, Height = 10, Components = [table] });
        }
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"A":[{"Flag":true}],"B":[{"Flag":"not-a-bool"}]}}"""));
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Equal(tables[1].Id, issue.ObjectId); Assert.Contains("TableB/行1/列1", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(tables[1], state.SelectedComponent); Assert.Same(shared, state.SelectedTableCell);
    }
}

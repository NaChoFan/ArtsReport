using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>普通表条件错误保留源单元格及规则序号，支持选中后修正并重新显式预览。</summary>
public sealed class DesignerRuntimeCellConditionTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"Amount":3}]}}""";

    private static async Task<(DesignerState State, TableObject Table, TableCell Cell)> CreateAsync()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        TableCell cell = new() { Text = "金额", ConditionalFormats = [new(), new() { Condition = Bad, Background = "#ff0000" }] };
        TableObject table = new() { Name = "ConditionTable", Width = 60, Height = 16, Columns = [new() { Width = 30 }, new() { Width = 30 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "标题" }, new() { Text = "正常" }] },
                new() { Height = 8, Cells = [new() { Text = "值" }, cell] }] };
        ReportBand band = new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 25, Components = [table] };
        page.Bands.Add(band); state.SelectBand(band); Assert.True(await state.ApplyPreviewDataAsync(Payload));
        return (state, table, cell);
    }

    /// <summary>七格式保留第2行第2列第2条件，选择实际源格，不把规则索引当业务行号。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateConditionOrdinal(string format)
    {
        var (state, table, cell) = await CreateAsync(); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("行2/列2/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        Assert.DoesNotContain(Bad, issue.Message); state.SelectValidationIssue(issue);
        Assert.Same(table, state.SelectedComponent); Assert.Same(cell, state.SelectedTableCell);
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>正式修改选中格的条件后撤旧问题，显式重供合成数据，完整预览输出修正后的样式。</summary>
    [Fact]
    public async Task SelectFixResupplyAndPreviewClosesLoop()
    {
        var (state, _, cell) = await CreateAsync(); Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code); state.SelectValidationIssue(issue);
        Assert.Same(cell, state.SelectedTableCell);
        state.SetSelectedTableCellConditions([new() { Condition = "[Fields.Amount] > 1", Background = "#00ff00" }]);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedTableCell);
        Assert.True(await state.ApplyPreviewDataAsync(Payload));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Contains("#00ff00", html);
        Assert.Null(state.ErrorMessage); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>重复规则第三位置保留实际归属与原异常，求值不重试；取消不通知且恢复宿主行源。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task RepeatedRulePreservesOccurrenceAndCancellation(bool cancel)
    {
        var (state, table, cell) = await CreateAsync(); ReportConditionalFormat shared = new() { Condition = Bad };
        cell.ConditionalFormats = [new(), shared, shared];
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Host";
        Exception original = cancel ? new OperationCanceledException() : new InvalidOperationException("synthetic-only");
        int evaluations = 0; List<string> calls = [];
        Exception? error = await Record.ExceptionAsync(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context, EvaluateExpression = (_, _) => ++evaluations == 1 ? false : throw original,
            TableCellConditionFailure = (owner, source, ordinal, failure) =>
            { Assert.Same(table, owner); Assert.Same(cell, source); Assert.Equal(2, ordinal); Assert.Same(original, failure); calls.Add("condition"); },
            TableCellFailure = (owner, source, failure) =>
            { Assert.Same(table, owner); Assert.Same(cell, source); Assert.Same(original, failure); calls.Add("cell"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
        }));
        Assert.Same(original, error); Assert.Equal(2, evaluations);
        Assert.Equal(cancel ? Array.Empty<string>() : new[] { "condition", "cell", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Host", context.CurrentDataSourceName);
    }

    /// <summary>矩阵正文角色使用独立条件上下文，没有普通Table归属，不能发普通条件通知。</summary>
    [Fact]
    public async Task MatrixRoleDoesNotBorrowOrdinaryConditionObserver()
    {
        MatrixObject matrix = new() { Width = 80, Height = 20, DataSourceName = "Rows", UseNativeCorner = true,
            RowExpression = "row", ColumnExpression = "column", ValueExpression = "value",
            Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = [new() { Condition = Bad }] } } } };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] }] }] };
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()])); int calls = 0;
        InvalidOperationException original = new("synthetic-only");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context, EvaluateExpression = (expression, _) => expression == Bad ? throw original : 1,
            TableCellConditionFailure = (_, _, _, _) => calls++,
        }));
        Assert.Same(original, error); Assert.Equal(0, calls);
    }
}

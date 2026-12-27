using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>原生角区内嵌正文失败保留源格和片段位置，不改求值、不冒普通Table源格或显示选区。</summary>
public sealed class DesignerRuntimeMatrixCornerFragmentTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";

    private static async Task<(DesignerState State, MatrixObject Matrix, TableCell Cell)> CreateAsync()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        foreach (string name in new[] { "Host", "Own" }) state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        TableCell cell = new() { Text = "前[1 + 1]后[UnsupportedRuntime(1)]" };
        MatrixObject matrix = new() { Name = "CornerFragment", Width = 80, Height = 20, DataSourceName = "Own", UseNativeCorner = true,
            RowDimensions = [new() { Expression = "[Fields.R]" }, new() { Expression = "[Fields.S]" }], ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]",
            Appearance = new() { Headers = [new() { RowHeaders = [new() { Text = "正常" }, cell] }] } };
        page.Bands.Add(new() { Name = "HostBand", Kind = ReportBandKind.Data, DataSourceName = "Host", Height = 30, Components = [matrix] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Host":[{"HostOnly":"HOST"}],"Own":[{"R":"A","S":"B","C":"C","V":3}]}}"""));
        return (state, matrix, cell);
    }

    /// <summary>七格式定位角区源列2的第2片段及UTF-16起点，选择Matrix，不自动选中文字。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateCornerFragment(string format)
    {
        var (state, matrix, cell) = await CreateAsync(); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result); var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        int character = cell.Text.IndexOf("[UnsupportedRuntime", StringComparison.Ordinal) + 1;
        Assert.Contains($"Appearance/Headers/1/RowHeaders/2/Text/表达式2/字符{character}/运行时表达式", issue.Path);
        Assert.Contains("UTF-16", issue.Message); Assert.DoesNotContain(Bad, issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>显式表达式优先或禁用表达式时不会求值坏正文，也不能产生片段伪诊断。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ExplicitAndDisabledPoliciesDoNotInventFragment(bool disabled)
    {
        var (state, _, cell) = await CreateAsync(); cell.AllowExpressions = !disabled; cell.Expression = disabled ? Bad : "[Fields.HostOnly]";
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>共享角区源格按实际第二物理出现定位，原异常及单次求值保持；取消无通知并恢复宿主上下文。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task SharedCornerKeepsOccurrenceAndOriginalError(bool cancel)
    {
        var (state, matrix, cell) = await CreateAsync(); cell.Text = "[repeat]";
        matrix.Appearance!.Headers[0].RowHeaders = [cell, cell];
        ReportExecutionContext context = new(); context.SetTable(new("Host", [new()])); context.SetTable(new("Own", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Outside";
        Exception original = cancel ? new OperationCanceledException() : new InvalidOperationException("synthetic-only");
        int count = 0; List<string> calls = [];
        Exception? error = await Record.ExceptionAsync(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, _) => expression != "[repeat]" ? 1 : ++count == 1 ? "ok" : throw original,
            MatrixCornerExpressionFailure = (owner, property, position, failure) =>
            {
                Assert.Same(matrix, owner); Assert.Equal("Appearance/Headers/1/RowHeaders/2", property);
                Assert.Equal((0, 0), position); Assert.Same(original, failure); calls.Add("fragment");
            },
            MatrixExpressionFailure = (owner, property, failure) =>
            { Assert.Same(matrix, owner); Assert.Equal("Appearance/Headers/1/RowHeaders/2", property); Assert.Same(original, failure); calls.Add("matrix"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
            TableCellExpressionFailure = (_, _, _, _) => calls.Add("ordinary-fragment"),
        }));
        Assert.Same(original, error); Assert.Equal(2, count);
        Assert.Equal(cancel ? Array.Empty<string>() : new[] { "fragment", "matrix", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Outside", context.CurrentDataSourceName);
    }
}

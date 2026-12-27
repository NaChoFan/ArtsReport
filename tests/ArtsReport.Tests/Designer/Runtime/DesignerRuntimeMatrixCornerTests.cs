using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>原生矩阵角区失败指向源外观模板格，不伪装为普通表格单元格或动态结果坐标。</summary>
public sealed class DesignerRuntimeMatrixCornerTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";

    private static async Task<(DesignerState State, MatrixObject Matrix)> CreateAsync()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        MatrixObject matrix = new() { Name = "CornerMatrix", Width = 80, Height = 20, DataSourceName = "Rows", UseNativeCorner = true,
            RowDimensions = [new() { Expression = "[Fields.R]" }, new() { Expression = "[Fields.S]" }], ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]",
            Appearance = new() { Headers = [new() { RowHeaders = [new() { Text = "正常" }, new() { Expression = Bad }] }] } };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","S":"B","C":"C","V":3}]}}"""));
        return (state, matrix);
    }

    /// <summary>七格式共享角区源模板位置，点击选择矩阵而非普通表Cell，保存点不含运行诊断。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateCornerTemplate(string format)
    {
        var (state, matrix) = await CreateAsync(); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("CornerMatrix/Appearance/Headers/1/RowHeaders/2/运行时表达式", issue.Path);
        Assert.DoesNotContain(Bad, issue.Message); state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent);
        Assert.Null(state.SelectedTableCell); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>显式和内嵌表达式保留真实角区下标，合并覆盖格沿历史政策仍单次求值，不能改成跳过坏格。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task CoveredAndInlineCornerKeepPhysicalPosition(bool covered)
    {
        var (state, matrix) = await CreateAsync(); var cells = matrix.Appearance!.Headers[0].RowHeaders;
        cells[1].Expression = null; cells[1].Text = "前缀 [UnsupportedRuntime(1)]";
        if (covered) cells[0].ColumnSpan = 2;
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("/Appearance/Headers/1/RowHeaders/2/Text/表达式1/字符4/运行时表达式", issue.Path);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>未启用原生角区时不求值源模板格，不因新增观察而引入错误。</summary>
    [Fact]
    public async Task DisabledCornerDoesNotInventFailure()
    {
        var (state, matrix) = await CreateAsync(); matrix.UseNativeCorner = false;
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>角区只发矩阵及组件观察，不伪报普通TableCell；原异常/单次求值/取消及外层上下文保持。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ObserverPreservesErrorAndCancellationWithoutTableCell(bool cancel)
    {
        var (state, matrix) = await CreateAsync(); matrix.Appearance!.Headers[0].RowHeaders[1].Expression = "fail";
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Host";
        IReadOnlyList<ReportDataRow> group = new[] { outside }; context.CurrentGroupRows = group;
        Exception original = cancel ? new OperationCanceledException() : new InvalidOperationException("synthetic-only");
        int evaluations = 0; List<string> calls = [];
        ReportLayoutOptions options = new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, _) => expression == "fail" ? Fail() : 1,
            MatrixExpressionFailure = (owner, property, failure) =>
            { Assert.Same(matrix, owner); Assert.Equal("Appearance/Headers/1/RowHeaders/2", property); Assert.Same(original, failure); calls.Add("matrix"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
            TableCellFailure = (_, _, _) => calls.Add("ordinary-cell"),
            TableCellExpressionFailure = (_, _, _, _) => calls.Add("ordinary-fragment"),
        };
        Exception? error = await Record.ExceptionAsync(() => new ReportLayoutEngine().LayoutAsync(state.Report, options));
        Assert.Same(original, error); Assert.Equal(1, evaluations);
        Assert.Equal(cancel ? Array.Empty<string>() : new[] { "matrix", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Host", context.CurrentDataSourceName); Assert.Same(group, context.CurrentGroupRows);

        object Fail() { evaluations++; throw original; }
    }

    /// <summary>相同ID的新矩阵不能借用旧角区目标，成功重试清除运行问题。</summary>
    [Fact]
    public async Task ReplacedMatrixCannotBorrowOldCornerTarget()
    {
        var (state, matrix) = await CreateAsync(); Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        MatrixObject replacement = new() { Id = matrix.Id, Name = matrix.Name, Width = matrix.Width, Height = matrix.Height,
            DataSourceName = "Rows", RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        state.Report.Pages[0].Bands[0].Components[0] = replacement;
        state.SelectValidationIssue(issue); Assert.NotSame(replacement, state.SelectedComponent);
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }
}

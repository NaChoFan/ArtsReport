using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>矩阵聚合后高亮条件定位源角色和规则物理序号，不将输出行列当模板索引。</summary>
public sealed class DesignerRuntimeMatrixHighlightTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";

    private static async Task<(DesignerState State, MatrixObject Matrix)> CreateAsync(string role = "Detail/Detail")
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        TableCell source = new() { ConditionalFormats = [new(), new() { Condition = Bad, Background = "#ff0000" }] };
        MatrixObject matrix = new() { Name = "HighlightMatrix", Width = 80, Height = 20, DataSourceName = "Rows",
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", Appearance = new() };
        if (role == "Detail/Total") matrix.Appearance.Detail.Total = source;
        else if (role == "Total/Detail") matrix.Appearance.Total = new() { Detail = source };
        else matrix.Appearance.Detail.Detail = source;
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":3}]}}"""));
        return (state, matrix);
    }

    /// <summary>七格式共用源明细角色及规则第2物理位置，诊断不进入保存点，点击仍选择矩阵。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateHighlightCondition(string format)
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
        Assert.Contains("Appearance/Detail/Detail/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        Assert.DoesNotContain(Bad, issue.Message); state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent);
        Assert.Null(state.SelectedTableCell); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>行总计/列总计/明细使用各自源角色路径，不按输出动态列号猜模板列。</summary>
    [Theory]
    [InlineData("Detail/Detail")][InlineData("Detail/Total")][InlineData("Total/Detail")]
    public async Task RolePathFollowsActualSourceTemplate(string role)
    {
        var (state, matrix) = await CreateAsync(role); Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("Appearance/" + role + "/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>空规则不执行，正常条件仍能在聚合后产出完整HTML，不因增加观察改变结果。</summary>
    [Fact]
    public async Task EmptyAndValidRulesKeepOutput()
    {
        var (state, matrix) = await CreateAsync(); matrix.Appearance!.Detail.Detail.ConditionalFormats[1].Condition = "Value > 1";
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Contains("#ff0000", html);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>多个角色复用同一模板格时保留共享标记和规则位置，不借首次发现路径伪造唯一角色。</summary>
    [Fact]
    public async Task SharedTemplateDoesNotGuessUniqueRole()
    {
        var (state, matrix) = await CreateAsync(); matrix.Appearance!.Detail.Total = matrix.Appearance.Detail.Detail;
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("Appearance/共享源格/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        Assert.DoesNotContain("Appearance/Detail/Detail/", issue.Path);
    }

    /// <summary>重复规则按实际第三位置失败，求值不重试；取消不通知，矩阵条件帧及宿主上下文finally恢复。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task RepeatedRulePreservesOrdinalErrorAndContext(bool cancel)
    {
        var (state, matrix) = await CreateAsync(); ReportConditionalFormat shared = new() { Condition = Bad };
        matrix.Appearance!.Detail.Detail.ConditionalFormats = [new(), shared, shared];
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Host";
        IReadOnlyList<ReportDataRow> group = new[] { outside }; context.CurrentGroupRows = group;
        Exception original = cancel ? new OperationCanceledException() : new InvalidOperationException("synthetic-only");
        int evaluations = 0; List<string> calls = [];
        Exception? error = await Record.ExceptionAsync(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) =>
            {
                if (expression != Bad) return 1;
                Assert.NotNull(execution.CurrentMatrixCell); Assert.Null(execution.CurrentRow); Assert.Null(execution.CurrentGroupRows);
                Assert.Equal("Rows", execution.CurrentDataSourceName);
                return ++evaluations == 1 ? false : throw original;
            },
            MatrixExpressionFailure = (owner, property, failure) =>
            { Assert.Same(matrix, owner); Assert.Equal("Appearance/Detail/Detail/ConditionalFormats/3/Condition", property); Assert.Same(original, failure); calls.Add("matrix"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
            TableCellFailure = (_, _, _) => calls.Add("ordinary-cell"),
        }));
        Assert.Same(original, error); Assert.Equal(2, evaluations);
        Assert.Equal(cancel ? Array.Empty<string>() : new[] { "matrix", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Host", context.CurrentDataSourceName);
        Assert.Same(group, context.CurrentGroupRows); Assert.Null(context.CurrentMatrixCell);
    }
}

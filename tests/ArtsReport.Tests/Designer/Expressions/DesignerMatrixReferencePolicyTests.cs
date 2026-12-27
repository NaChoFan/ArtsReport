using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>交叉表预检只发现正式生效的维度与聚合输入，避免旧兼容字段制造误报。</summary>
public sealed class DesignerMatrixReferencePolicyTests
{
    private static (DesignerState State, MatrixObject Matrix) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[]",
            Fields = [new() { Name = "R" }, new() { Name = "C" }, new() { Name = "V", DataType = "Decimal" }] });
        MatrixObject matrix = new() { Name = "PolicyMatrix", Width = 80, Height = 20, DataSourceName = "Rows",
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        return (state, matrix);
    }

    /// <summary>有效多级维度覆盖错误旧属性，预检与正式脱敏JSON到HTML输出一致。</summary>
    [Fact]
    public async Task ActiveDimensionsSuppressLegacyFalsePositiveThroughPreview()
    {
        var (state, matrix) = Create(); matrix.RowExpression = "[Fields.LegacyMissing]"; matrix.ColumnExpression = "[Parameters.LegacyMissing]";
        matrix.RowDimensions = [new(), new() { Expression = "[Fields.R]" }]; matrix.ColumnDimensions = [new(), new() { Expression = "[Fields.C]" }];
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"合成行","C":"合成列","V":7}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Contains("合成行", html); Assert.Contains("合成列", html);
        Assert.DoesNotContain("LegacyMissing", html); Assert.Null(state.ErrorMessage);
    }

    /// <summary>Count忽略无效值字段，其他四种聚合必须继续检查有效ValueExpression。</summary>
    [Theory]
    [InlineData(MatrixAggregateKind.Count, false)]
    [InlineData(MatrixAggregateKind.Sum, true)][InlineData(MatrixAggregateKind.Average, true)]
    [InlineData(MatrixAggregateKind.Minimum, true)][InlineData(MatrixAggregateKind.Maximum, true)]
    public void AggregateValuePolicyMatchesRuntime(MatrixAggregateKind aggregate, bool shouldCheck)
    {
        var (state, matrix) = Create(); matrix.AggregateKind = aggregate; matrix.ValueExpression = "[Fields.Missing]"; state.ValidateReport();
        Assert.Equal(shouldCheck, state.ValidationIssues.Any(issue => issue.Code == "EXPRESSION_FIELD_NOT_FOUND" && issue.Path.EndsWith("/ValueExpression", StringComparison.Ordinal)));
    }

    /// <summary>全部集合项为空时回退旧属性；缺字段保留旧属性路径，不把空集合当有效配置。</summary>
    [Theory]
    [InlineData(true)][InlineData(false)]
    public void EmptyDimensionsFallBackToLegacy(bool row)
    {
        var (state, matrix) = Create(); matrix.RowDimensions = [new(), new() { Expression = " " }]; matrix.ColumnDimensions = [new()];
        if (row) matrix.RowExpression = "[Fields.Missing]"; else matrix.ColumnExpression = "[Fields.Missing]";
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.EndsWith(row ? "/RowExpression" : "/ColumnExpression", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent);
    }

    /// <summary>空项和重复同对象不压缩物理下标；多个诊断均选择同一实际Matrix，编辑撤旧问题。</summary>
    [Fact]
    public void RepeatedDimensionsKeepPhysicalOccurrence()
    {
        var (state, matrix) = Create(); MatrixDimensionDefinition shared = new() { Expression = "[Fields.Missing]" };
        matrix.RowDimensions = [new(), shared, shared]; state.ValidateReport();
        var issues = state.ValidationIssues.Where(item => item.Code == "EXPRESSION_FIELD_NOT_FOUND").ToArray();
        Assert.Equal(2, issues.Length); Assert.Contains(issues, item => item.Path.EndsWith("RowDimensions/2/Expression", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path.EndsWith("RowDimensions/3/Expression", StringComparison.Ordinal));
        state.SelectValidationIssue(issues[1]); Assert.Same(matrix, state.SelectedComponent);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>过滤不因Count或兼容属性失效而跳过检查；共享发现不读取数据也不修改模板。</summary>
    [Fact]
    public void FilterAndDiscoveryRemainIndependentOfAggregate()
    {
        var (state, matrix) = Create(); matrix.AggregateKind = MatrixAggregateKind.Count; matrix.ValueExpression = "[Fields.Unused]";
        matrix.FilterExpression = "[Parameters.NotDefined]"; state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.EndsWith("/FilterExpression", issue.Path);
        var found = ReportMatrixExpressionReferences.Find(matrix);
        Assert.Equal(new[] { "FilterExpression", "RowExpression", "ColumnExpression" }, found.Select(item => item.Property));
        Assert.Equal("[Fields.Unused]", matrix.ValueExpression);
    }
}

using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>交叉表空源回退不能被编辑器误描述成继承外层Band；明确缺源与未声明源保持不同边界。</summary>
public sealed class DesignerMatrixUnboundContextTests
{
    private static (DesignerState State, MatrixObject Matrix) Create(string? source)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "First", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "R" }, new() { Name = "C" }, new() { Name = "V", DataType = "Decimal" }] });
        state.Report.DataSources.Add(new() { Name = "Host", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "HostOnly" }] });
        MatrixObject matrix = new() { Name = "IndependentMatrix", DataSourceName = source, Width = 70, Height = 20,
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        ReportBand band = new() { Name = "HostBand", Kind = ReportBandKind.Data, DataSourceName = "Host", Height = 25, Components = [matrix] };
        page.Bands.Add(band); state.SelectBand(band); state.SelectComponent(matrix); return (state, matrix);
    }

    /// <summary>null/空串/空白按运行的空源政策解释，不展示Host字段，预检只提示未知而非按Host确定缺字段。</summary>
    [Theory]
    [InlineData(null)][InlineData("")][InlineData(" ")]
    public async Task UnspecifiedSourceDoesNotBorrowHost(string? source)
    {
        var (state, matrix) = Create(source); var context = state.GetMatrixExpressionContext(matrix);
        Assert.Null(context.DataSourceName); Assert.Contains("第一张可用表", context.Description); Assert.Contains("不继承", context.Description);
        Assert.DoesNotContain(DesignerExpressionCatalog.Build(state.Report, context.DataSourceName), item => item.Category == "字段");
        Assert.False((await DesignerExpressionSample.EvaluateAsync(state.Report, context.DataSourceName, "[Fields.R]", """{"R":"synthetic"}""")).Succeeded);
        state.ValidateReport(); Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_INDEPENDENT_SOURCE_UNVERIFIED");
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal) && item.Severity == ReportValidationSeverity.Error);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
    }

    /// <summary>明确存在源可供候选，明确错误源仍报Error，不把严格缺源降成空源回退提示。</summary>
    [Theory]
    [InlineData("First", false)][InlineData("Missing", true)]
    public void ExplicitSourceKeepsExistingPolicy(string source, bool missing)
    {
        var (state, matrix) = Create(source); Assert.Equal(source, state.GetMatrixExpressionContext(matrix).DataSourceName); state.ValidateReport();
        Assert.Equal(missing, state.ValidationIssues.Any(item => item.Code == "EXPRESSION_FIELD_SOURCE_UNAVAILABLE" && item.Severity == ReportValidationSeverity.Error));
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_INDEPENDENT_SOURCE_UNVERIFIED");
    }

    /// <summary>未指定源时参数错误仍是确定Error，不能因字段上下文未知而降级。</summary>
    [Fact]
    public void ParameterFailureRemainsErrorWithUnknownSource()
    {
        var (state, matrix) = Create(null); matrix.RowExpression = "[Parameters.Missing]";
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity);
    }

    /// <summary>真实受控预览仍沿历史第一表回退，不能因提示修复改成外层Host或禁止运行。</summary>
    [Fact]
    public async Task ActualPreviewStillUsesFirstRuntimeTable()
    {
        var (state, matrix) = Create(null);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"First":[{"R":"FIRST_R","C":"FIRST_C","V":2}],"Host":[{"HostOnly":"HOST_ONLY"}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.Contains("FIRST_R", html); Assert.Contains("FIRST_C", html); Assert.Null(state.ErrorMessage);
        Assert.Null(matrix.DataSourceName);
        Assert.Null(state.GetMatrixExpressionContext(new() { Id = matrix.Id }).DataSourceName);
    }
}

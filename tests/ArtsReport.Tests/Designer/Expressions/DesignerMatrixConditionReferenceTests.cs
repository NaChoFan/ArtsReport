using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>矩阵角色条件按聚合帧而非宿主/独立表行解释引用，静态预检不执行条件。</summary>
public sealed class DesignerMatrixConditionReferenceTests
{
    private static (DesignerState State, MatrixObject Matrix) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        foreach (string name in new[] { "Host", "Own" }) state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "Known" }, new() { Name = "R" }, new() { Name = "C" }, new() { Name = "V" }] });
        MatrixObject matrix = new() { Name = "RoleMatrix", Width = 80, Height = 20, DataSourceName = "Own",
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", Appearance = new() };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Host", Height = 30, Components = [matrix] });
        return (state, matrix);
    }

    /// <summary>即使Host与Own都声明字段，正文条件也无普通当前行；参数缺失仍保持Error并选择Matrix。</summary>
    [Fact]
    public void BodyFieldsDoNotBorrowEitherSchema()
    {
        var (state, matrix) = Create(); matrix.Appearance!.Detail.Detail.ConditionalFormats = [new(), new() { Condition = "[Fields.Known] > [Parameters.Missing]" }];
        state.ValidateReport();
        var field = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_MATRIX_CONDITION_ROW_UNAVAILABLE");
        Assert.Equal(ReportValidationSeverity.Warning, field.Severity); Assert.EndsWith("Appearance/Detail/Detail/ConditionalFormats/2/Condition", field.Path);
        var parameter = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.Equal(ReportValidationSeverity.Error, parameter.Severity); state.SelectValidationIssue(parameter);
        Assert.Same(matrix, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code is "EXPRESSION_FIELD_NOT_FOUND" or "EXPRESSION_INDEPENDENT_SOURCE_UNVERIFIED");
    }

    /// <summary>表头/行标题保留原不支持Error，同时参数引用仍可检查，不能降级或重复造另一套上下文提示。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void HeaderRolesExplainUnsupportedContext(bool rowHeader)
    {
        var (state, matrix) = Create(); TableCell source = new() { ConditionalFormats = [new() { Condition = "[Parameters.Missing] > 1" }] };
        matrix.Appearance!.Headers = [new()];
        if (rowHeader) matrix.Appearance.Headers[0].RowHeaders = [source]; else matrix.Appearance.Headers[0].Detail = source;
        state.ValidateReport(); Assert.Contains(state.ValidationIssues, item => item.Code == "MATRIX_HIGHLIGHT_CONTEXT_UNSUPPORTED" && item.Severity == ReportValidationSeverity.Error);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity); Assert.Contains("Appearance/Headers/1/", issue.Path);
    }

    /// <summary>共享源格的声明角色各自保留路径，重复规则物理2/3位置不压缩；不猜动态输出坐标。</summary>
    [Fact]
    public void SharedDeclaredRolesAndRepeatedRulesKeepPaths()
    {
        var (state, matrix) = Create(); ReportConditionalFormat shared = new() { Condition = "[Parameters.Missing] > 1" };
        matrix.Appearance!.Detail.Detail.ConditionalFormats = [new(), shared, shared]; matrix.Appearance.Detail.Total = matrix.Appearance.Detail.Detail;
        state.ValidateReport(); var issues = state.ValidationIssues.Where(item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND").ToArray(); Assert.Equal(4, issues.Length);
        foreach (string role in new[] { "Detail/Detail", "Detail/Total" })
        foreach (int rule in new[] { 2, 3 }) Assert.Contains(issues, issue => issue.Path.EndsWith($"Appearance/{role}/ConditionalFormats/{rule}/Condition", StringComparison.Ordinal));
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
    }

    /// <summary>有效聚合Value条件与引用字面量不产生字段伪诊断，显式合成数据可完成实际样式预览。</summary>
    [Fact]
    public async Task AggregateConditionPrecheckAndPreviewStaySeparate()
    {
        var (state, matrix) = Create(); matrix.Appearance!.Detail.Detail.ConditionalFormats = [new() { Condition = "Value > 1", Background = "#00ff00" }];
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Host":[{"Known":99}],"Own":[{"R":"A","C":"B","V":3,"Known":99}]}}"""));
        Assert.Contains("#00ff00", await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }

    /// <summary>潜在未启用的小计角色仍核对参数，源物理层2/列2不因空项压缩。</summary>
    [Fact]
    public void LatentSubtotalRolesKeepPhysicalPaths()
    {
        var (state, matrix) = Create(); matrix.Appearance!.Subtotals = [new(), new() { Subtotals = [new(), new() { ConditionalFormats = [new() { Condition = "[Parameters.Missing] > 1" }] }] }];
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.EndsWith("Appearance/Subtotals/2/Subtotals/2/ConditionalFormats/1/Condition", issue.Path);
    }

    /// <summary>角色条件里的引用字面量不当成实际参数或字段，不执行条件来推断是否有效。</summary>
    [Fact]
    public void RoleReferenceLiteralsDoNotInventIssues()
    {
        var (state, matrix) = Create(); matrix.Appearance!.Detail.Detail.ConditionalFormats = [new() { Condition = "\"[Fields.Known]\" == \"[Parameters.Missing]\"" }];
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }
}

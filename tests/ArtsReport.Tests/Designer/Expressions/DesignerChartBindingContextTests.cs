using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>图表有效系列及声明源的编辑/预检使用正式优先政策，不将历史回退冒充继承Band。</summary>
public sealed class DesignerChartBindingContextTests
{
    private static (DesignerState State, ChartObject Chart) Create(string? source)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "First", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "Cat" }, new() { Name = "Val", DataType = "Decimal" }] });
        state.Report.DataSources.Add(new() { Name = "Host", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "HostOnly" }] });
        ChartObject chart = new() { Name = "BindingChart", Width = 90, Height = 35, DataSourceName = source, CategoryExpression = "[Fields.Cat]", ValueExpression = "[Fields.Val]" };
        ReportBand band = new() { Name = "HostBand", Kind = ReportBandKind.Data, Height = 40, DataSourceName = "Host", Components = [chart] };
        page.Bands.Add(band); state.SelectBand(band); state.SelectComponent(chart); return (state, chart);
    }

    /// <summary>未声明源的null/空/白不借Host架构，不猜首表候选；字段样例拒绝，静态保持待验证。</summary>
    [Theory]
    [InlineData(null)][InlineData("")][InlineData(" ")]
    public async Task UnspecifiedChartSourceIsNotBandInheritance(string? source)
    {
        var (state, chart) = Create(source); var context = state.GetChartExpressionContext(chart);
        Assert.Null(context.DataSourceName); Assert.Contains("不继承外层带", context.Description);
        Assert.DoesNotContain(DesignerExpressionCatalog.Build(state.Report, context.DataSourceName), item => item.Category == "字段");
        Assert.False((await DesignerExpressionSample.EvaluateAsync(state.Report, context.DataSourceName, "[Fields.Val]", """{"Val":7}""")).Succeeded);
        state.ValidateReport(); Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_INDEPENDENT_SOURCE_UNVERIFIED");
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal) && item.Severity == ReportValidationSeverity.Error);
    }

    /// <summary>空白系列源继承图表，有效系列覆盖旧值，空系列及被覆盖旧分类不制造字段误报。</summary>
    [Fact]
    public void ActiveSeriesAndWhitespaceOverridesShareRuntimePolicy()
    {
        var (state, chart) = Create("First"); chart.ValueExpression = "[Fields.LegacyMissing]"; chart.CategoryExpression = "[Fields.LegacyCategoryMissing]";
        ChartSeriesDefinition series = new() { DataSourceName = " ", CategoryExpression = "[Fields.Cat]", ValueExpression = "[Fields.Val]" };
        chart.Series = [new() { CategoryExpression = "[Fields.Unused]" }, series];
        Assert.Equal("First", state.GetChartExpressionContext(chart, series).DataSourceName);
        var found = ReportChartExpressionReferences.Find(chart); Assert.Equal(2, found.Count);
        Assert.All(found, item => { Assert.Equal("First", item.Source); Assert.StartsWith("系列/2/", item.Property); });
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>明确缺源仍作为配置错误，并额外告知历史首表回退风险，不冒充已解析实际表。</summary>
    [Fact]
    public void MissingDeclaredSourceKeepsErrorAndExplainsFallbackRisk()
    {
        var (state, chart) = Create("Missing"); var context = state.GetChartExpressionContext(chart);
        Assert.Equal("Missing", context.DataSourceName); Assert.Contains("仍可能回退", context.Description);
        state.ValidateReport(); Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_SOURCE_UNAVAILABLE" && item.Severity == ReportValidationSeverity.Error);
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_CHART_SOURCE_FALLBACK_POSSIBLE" && item.Severity == ReportValidationSeverity.Warning);
    }

    /// <summary>相同系列对象重复出现仍保留各自物理序号，问题选择实际Chart，不按系列显示名猜。</summary>
    [Fact]
    public void RepeatedSeriesPreservePhysicalOccurrenceAndNavigation()
    {
        var (state, chart) = Create("First"); ChartSeriesDefinition shared = new() { Name = "Same", CategoryExpression = "\"fixed\"", ValueExpression = "[Fields.Missing]" };
        chart.Series = [new(), shared, shared]; state.ValidateReport();
        var issues = state.ValidationIssues.Where(item => item.Code == "EXPRESSION_FIELD_NOT_FOUND").ToArray(); Assert.Equal(2, issues.Length);
        Assert.Contains(issues, item => item.Path.EndsWith("系列/2/ValueExpression", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path.EndsWith("系列/3/ValueExpression", StringComparison.Ordinal));
        state.SelectValidationIssue(issues[1]); Assert.Same(chart, state.SelectedComponent);
    }

    /// <summary>空分类继承图表分类，外部同值系列不能借编辑器上下文，纯参数错误不随空源降级。</summary>
    [Fact]
    public void CategoryFallbackAndForeignSeriesStayExplicit()
    {
        var (state, chart) = Create("First"); ChartSeriesDefinition series = new() { CategoryExpression = " ", ValueExpression = "[Fields.Val]" }; chart.Series.Add(series);
        Assert.Equal("[Fields.Cat]", ReportChartExpressionReferences.Find(chart)[0].Expression);
        Assert.Null(state.GetChartExpressionContext(chart, new() { ValueExpression = series.ValueExpression }).DataSourceName);
        chart.DataSourceName = null; series.ValueExpression = "[Parameters.Missing]"; state.ValidateReport();
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND" && item.Severity == ReportValidationSeverity.Error);
    }
}

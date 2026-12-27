using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>条件预检复用字段参数与行归属诊断，不执行条件、不把组件条件借作自有表取数。</summary>
public sealed class DesignerConditionReferenceTests
{
    private static (DesignerState State, ReportComponent Component) Create(string kind = "text")
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Host", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "Known" }] });
        state.Report.DataSources.Add(new() { Name = "Own", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "Missing" }, new() { Name = "Cat" }, new() { Name = "Val" }] });
        ReportComponent component = kind switch
        {
            "chart" => new ChartObject { DataSourceName = "Own", CategoryExpression = "[Fields.Cat]", ValueExpression = "[Fields.Val]" },
            "matrix" => new MatrixObject { DataSourceName = "Own", RowExpression = "[Fields.Cat]", ColumnExpression = "[Fields.Cat]", ValueExpression = "[Fields.Val]" },
            "table" => new TableObject { Columns = [new() { Width = 30 }], Rows = [new() { Height = 8, Cells = [new() { Text = "正常" }] }] },
            _ => new TextObject { Text = "正常" },
        };
        component.Name = "Conditional"; component.Width = 60; component.Height = 15;
        component.ConditionalFormats = [new(), new() { Condition = "[Fields.Missing] > [Parameters.Missing]" }];
        var band = new ReportBand { Name = "HostBand", Kind = ReportBandKind.Data, DataSourceName = "Host", Height = 20, Components = [component] };
        page.Bands.Add(band); state.SelectBand(band); return (state, component);
    }

    /// <summary>各组件自身条件读取宿主行源，即使Chart/Matrix自有表存在同名字段也不能掩盖Host缺字段。</summary>
    [Theory]
    [InlineData("text")][InlineData("chart")][InlineData("matrix")][InlineData("table")]
    public void ComponentConditionsUseHostSchemaAndPhysicalRule(string kind)
    {
        var (state, component) = Create(kind); state.ValidateReport();
        foreach (string code in new[] { "EXPRESSION_FIELD_NOT_FOUND", "EXPRESSION_PARAMETER_NOT_FOUND" })
        {
            var issue = Assert.Single(state.ValidationIssues, item => item.Code == code);
            Assert.EndsWith("ConditionalFormats/2/Condition", issue.Path); Assert.Equal(ReportValidationSeverity.Error, issue.Severity);
            state.SelectValidationIssue(issue); Assert.Same(component, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        }
    }

    /// <summary>禁止正文表达式不禁止独立条件；条件问题仍保留源Cell行列且正文中的假字段不被扫描。</summary>
    [Fact]
    public void DisabledCellTextStillChecksConditions()
    {
        var (state, component) = Create("table"); var table = Assert.IsType<TableObject>(component); component.ConditionalFormats.Clear();
        TableCell cell = new() { AllowExpressions = false, Text = "[Fields.NotRead]", ConditionalFormats = [new(), new() { Condition = "[Fields.Missing] > 1" }] };
        table.Columns.Add(new() { Width = 30 }); table.Rows[0].Cells.Add(new());
        table.Rows.Add(new() { Height = 8, Cells = [new(), cell] }); state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.EndsWith("行2/列2/ConditionalFormats/2/Condition", issue.Path); Assert.DoesNotContain("NotRead", issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(table, state.SelectedComponent); Assert.Same(cell, state.SelectedTableCell);
    }

    /// <summary>空项与重复同一规则对象保留源物理出现序号，不按IndexOf压到首次。</summary>
    [Fact]
    public void RepeatedRulesPreserveBothOccurrences()
    {
        var (state, component) = Create(); ReportConditionalFormat shared = new() { Condition = "[Parameters.Missing] > 1" };
        component.ConditionalFormats = [new(), shared, shared]; state.ValidateReport();
        var issues = state.ValidationIssues.Where(item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND").ToArray(); Assert.Equal(2, issues.Length);
        Assert.EndsWith("ConditionalFormats/2/Condition", issues[0].Path); Assert.EndsWith("ConditionalFormats/3/Condition", issues[1].Path);
    }

    /// <summary>引用字符串中的字段示例不是实际字段引用，空条件不产生诊断。</summary>
    [Fact]
    public void LiteralsAndEmptyRulesDoNotInventReferences()
    {
        var (state, component) = Create(); component.ConditionalFormats = [new(), new() { Condition = "\"[Fields.Missing]\" == \"[Parameters.Missing]\"" }];
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>固定区域字段仍待行上下文验证，参数缺失仍Error，不随字段一起降级。</summary>
    [Fact]
    public void FixedBandKeepsParameterErrorAndFieldWarning()
    {
        var (state, _) = Create(); state.Report.Pages[0].Bands[0].Kind = ReportBandKind.PageFooter; state.ValidateReport();
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND" && item.Severity == ReportValidationSeverity.Warning);
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND" && item.Severity == ReportValidationSeverity.Error);
    }

    /// <summary>子带条件沿实际父记录架构，不能用Child自身另一源名制造字段缺失。</summary>
    [Fact]
    public void ChildConditionInheritsParentSchema()
    {
        var (state, component) = Create(); var page = state.Report.Pages[0]; page.Bands[0].Components.Clear();
        component.ConditionalFormats = [new() { Condition = "[Fields.Known] > 1" }];
        page.Bands.Add(new() { Name = "Child1", Kind = ReportBandKind.Child, ParentBandName = "HostBand", DataSourceName = "Own", Height = 20, Components = [component] });
        state.ValidateReport(); Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
    }

    /// <summary>共享分组条件逐根架构检查，缺字段的根路径不被组带源或另一根掩盖。</summary>
    [Fact]
    public void GroupConditionChecksEachRootSchema()
    {
        var (state, component) = Create(); var page = state.Report.Pages[0]; page.Bands[0].Components.Clear();
        component.ConditionalFormats = [new() { Condition = "[Fields.Known] > 1" }];
        page.Bands.Add(new() { Name = "OtherRoot", Kind = ReportBandKind.Data, DataSourceName = "Own", Height = 20 });
        page.Bands.Add(new() { Name = "Group1", Kind = ReportBandKind.GroupHeader, DataSourceName = "Host", Height = 10, Components = [component] });
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("根带/OtherRoot/数据源/Own/ConditionalFormats/1/Condition", issue.Path);
        Assert.Equal(ReportValidationSeverity.Warning, issue.Severity); state.SelectValidationIssue(issue); Assert.Same(component, state.SelectedComponent);
    }

    /// <summary>修正条件撤旧引用问题，显式合成数据进入完整HTML，预检自身不需要读取SQL。</summary>
    [Fact]
    public async Task FixReferenceThenExplicitPreviewCompletesLoop()
    {
        var (state, component) = Create(); state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND"); state.SelectValidationIssue(issue);
        state.SetComponentConditions(component, [new() { Condition = "[Fields.Known] > 1", Background = "#00ff00" }]);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedComponent);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Host":[{"Known":3}],"Own":[]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.Contains("#00ff00", html); Assert.Null(state.ErrorMessage);
    }
}

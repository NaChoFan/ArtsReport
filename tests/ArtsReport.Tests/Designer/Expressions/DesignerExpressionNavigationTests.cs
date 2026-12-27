using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>表达式校验复用fx引用规则，问题能定位实际组件/单元格，过期诊断不跨文档生效。</summary>
public sealed class DesignerExpressionNavigationTests
{
    private static (DesignerState State, ReportBand Band) Create()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Fields = [new() { Name = "Amount", DataType = "Decimal" }] });
        var band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.DataSourceName = "Rows";
        band.Components.Clear();
        state.SelectBand(band);
        return (state, band);
    }

    /// <summary>错误含明确组件与属性位置；嵌套组件也通过原选择链定位，不创建撤销步骤。</summary>
    [Fact]
    public void LocatesNestedComponentFromReferenceIssue()
    {
        var (state, band) = Create();
        TextObject text = new() { Name = "InnerText", Width = 20, Height = 8, Expression = "[Fields.Missing]" };
        band.Components.Add(new ContainerObject { Name = "Box", Width = 50, Height = 15, Components = [text] });
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity);
        Assert.Contains("InnerText/Expression", issue.Path);
        state.SelectReport();
        state.SelectValidationIssue(issue);
        Assert.Same(text, state.SelectedComponent);
        Assert.Same(band, state.SelectedBand);
    }

    /// <summary>表格问题选择具体物理行列的当前单元格，而非仅选整表。</summary>
    [Fact]
    public void LocatesExactTableCell()
    {
        var (state, band) = Create();
        TableCell missing = new() { Expression = "[Parameters.NotDefined]" };
        TableObject table = new() { Name = "Table1", Width = 60, Height = 16, Columns = [new() { Width = 30 }, new() { Width = 30 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "标题" }, new() { Text = "金额" }] },
                new() { Height = 8, Cells = [new() { Expression = "[Fields.Amount]" }, missing] }] };
        band.Components.Add(table);
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.Contains("行2/列2/Expression", issue.Path);
        state.SelectValidationIssue(issue);
        Assert.Same(table, state.SelectedComponent);
        Assert.Same(missing, state.SelectedTableCell);
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
    }

    /// <summary>模型编辑立即撤下旧表达式问题；旧按钮回执不能重新定位已失效目标。</summary>
    [Fact]
    public void EditingInvalidatesOldIssuesAndTargets()
    {
        var (state, band) = Create();
        TextObject text = new() { Width = 30, Height = 8, Expression = "[Fields.Missing]" };
        band.Components.Add(text);
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        text.Expression = "[Fields.Amount]";
        state.MarkChanged();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        state.SelectReport();
        state.SelectValidationIssue(issue);
        Assert.Null(state.SelectedComponent);
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>非数据带的行上下文与未知字段架构只能提示，不能冒称确定错误。</summary>
    [Fact]
    public void NonDataRowsAndUnknownSchemaAreAdvisory()
    {
        var (state, _) = Create();
        var header = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.PageHeader);
        header.DataSourceName = "Rows";
        header.Components.Add(new TextObject { Width = 30, Height = 8, Expression = "[Fields.Amount]" });
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
        Assert.Equal(ReportValidationSeverity.Warning, issue.Severity);
        state.Report.DataSources[0].Fields.Clear();
        var reference = Assert.Single(DesignerExpressionReferences.Check(state.Report, "Rows", "[Fields.Amount]"));
        Assert.Equal("FIELD_SCHEMA_UNAVAILABLE", reference.Code);
        Assert.False(reference.IsError);
    }

    /// <summary>图表自有行源不受外层页眉无当前行影响；禁用表达式的文本不被按代码诊断。</summary>
    [Fact]
    public void IndependentSourceAndDisabledExpressionsRespectContext()
    {
        var (state, _) = Create();
        var header = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.PageHeader);
        header.Components.Add(new ChartObject { Name = "Chart1", Width = 40, Height = 15, DataSourceName = "Rows", CategoryExpression = "[Fields.Amount]", ValueExpression = "[Fields.Missing]" });
        header.Components.Add(new TextObject { Width = 30, Height = 8, AllowExpressions = false, Expression = "[Fields.NotCode]" });
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity);
        Assert.Contains("Chart1/ValueExpression", issue.Path);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
    }

    /// <summary>新建文档清除旧表达式定位；不能借稳定ID跨报告选中旧对象。</summary>
    [Fact]
    public void NewDocumentDropsOldExpressionIssues()
    {
        var (state, band) = Create();
        band.Components.Add(new TextObject { Width = 20, Height = 8, Expression = "[Fields.Missing]" });
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        state.NewReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        state.SelectValidationIssue(issue);
        Assert.Null(state.SelectedComponent);
    }
}

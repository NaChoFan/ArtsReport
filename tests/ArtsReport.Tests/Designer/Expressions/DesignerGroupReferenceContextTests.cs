using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>组带组件预检按实际分组根源解释，多个根上下文不混淆，未知根不借组带自身源。</summary>
public sealed class DesignerGroupReferenceContextTests
{
    private static (DesignerState State, ReportBand Group) Create(ReportBandKind kind, bool multiple = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Real" }] });
        state.Report.DataSources.Add(new() { Name = "Second", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Different" }] });
        state.Report.DataSources.Add(new() { Name = "Other", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Decoy" }] });
        page.Bands.Add(new() { Name = "DataA", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 10 });
        if (multiple) page.Bands.Add(new() { Name = "DataB", Kind = ReportBandKind.Data, DataSourceName = "Second", Height = 10 });
        ReportBand group = new() { Name = "GroupBand", Kind = kind, DataSourceName = "Other", Height = 10 };
        page.Bands.Add(group); return (state, group);
    }

    /// <summary>组头及组尾普通字段都检查实际Rows，不因自身Other缺少Real而误报。</summary>
    [Theory]
    [InlineData(ReportBandKind.GroupHeader)][InlineData(ReportBandKind.GroupFooter)]
    public void SingleRootUsesActualSchema(ReportBandKind kind)
    {
        var (state, group) = Create(kind); group.Components.Add(new TextObject { Width = 60, Height = 4, Text = "[Fields.Real]" });
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Single(state.ValidationIssues, issue => issue.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
    }

    /// <summary>多根缺字段只标明缺失的根及源，表格Cell问题仍定位原单元格。</summary>
    [Fact]
    public void MultipleRootsKeepSpecificSourceAndCellTarget()
    {
        var (state, group) = Create(ReportBandKind.GroupHeader, true); TableCell cell = new() { Text = "[Fields.Real]" };
        group.Components.Add(new TableObject { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [cell] }] });
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("根带/DataB/数据源/Second/行1/列1", issue.Path); Assert.Contains("Second", issue.Message);
        Assert.Equal(ReportValidationSeverity.Warning, issue.Severity); state.SelectValidationIssue(issue); Assert.Same(cell, state.SelectedTableCell);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>没有根或只有无源虚拟根时仍未知，不能借组带Other中的Decoy定义判断字段有效。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void MissingOrVirtualRootDoesNotBorrowGroupSource(bool virtualRoot)
    {
        var (state, group) = Create(ReportBandKind.GroupFooter); var page = state.Report.Pages[0];
        if (virtualRoot) page.Bands[0].DataSourceName = null; else page.Bands.RemoveAt(0);
        group.Components.Add(new TextObject { Width = 60, Height = 4, Text = "[Fields.Decoy]" }); state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_SOURCE_UNAVAILABLE");
        Assert.Equal(ReportValidationSeverity.Warning, issue.Severity);
    }

    /// <summary>多根不重复纯参数问题，参数缺失仍是确定性Error，不受字段上下文降级影响。</summary>
    [Fact]
    public void ParameterOnlyIssueIsNotRepeatedOrDowngraded()
    {
        var (state, group) = Create(ReportBandKind.GroupHeader, true);
        group.Components.Add(new TextObject { Width = 60, Height = 4, Expression = "[Parameters.NotDefined]" }); state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_PARAMETER_NOT_FOUND");
        Assert.Equal(ReportValidationSeverity.Error, issue.Severity); Assert.DoesNotContain("根带/", issue.Path);
    }

    /// <summary>组带中的独立Matrix明确使用Other，不按外层多个根源重复或覆盖其上下文。</summary>
    [Fact]
    public void IndependentMatrixSourceRemainsIndependent()
    {
        var (state, group) = Create(ReportBandKind.GroupFooter, true);
        group.Components.Add(new MatrixObject { Width = 60, Height = 15, DataSourceName = "Other", RowExpression = "[Fields.Decoy]",
            ColumnExpression = "[Fields.Decoy]", AggregateKind = MatrixAggregateKind.Count }); state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }
}

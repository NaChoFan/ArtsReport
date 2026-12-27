using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>子带静态引用跟随实际父记录源，孤儿/循环/歧义不按自身源伪造上下文。</summary>
public sealed class DesignerChildReferenceContextTests
{
    private static (DesignerState State, ReportBand Root, ReportBand Child) Create(bool nested = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Real" }] });
        state.Report.DataSources.Add(new() { Name = "Other", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Decoy" }] });
        ReportBand root = new() { Name = "Root", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 10 };
        ReportBand child = new() { Name = "Child", Kind = ReportBandKind.Child, ParentBandName = nested ? "Middle" : "Root", DataSourceName = "Other", Height = 10 };
        page.Bands.Add(root);
        if (nested) page.Bands.Add(new() { Name = "Middle", Kind = ReportBandKind.Child, ParentBandName = "Root", DataSourceName = "Other", Height = 10 });
        page.Bands.Add(child); return (state, root, child);
    }

    /// <summary>直接/递归子带真实字段不因Other架构缺失误报；预检仍保留行上下文提示而不承诺有行。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void RealParentFieldIsNotCheckedAgainstChildSource(bool nested)
    {
        var (state, root, child) = Create(nested); child.Components.Add(new TextObject { Width = 60, Height = 4, Text = "[Fields.Real]" });
        Assert.Same(root, ReportBandExpressionReferences.GetChildRowOwner(state.Report.Pages[0], child)); state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains(state.ValidationIssues, issue => issue.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
    }

    /// <summary>Other独有字段不能掩盖实际Rows缺字段；表格单元格也走同一父源并能定位原Cell。</summary>
    [Fact]
    public void TableCellChecksActualParentSchemaAndKeepsSelection()
    {
        var (state, _, child) = Create(); TableCell cell = new() { Text = "[Fields.Decoy]" };
        TableObject table = new() { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [cell] }] }; child.Components.Add(table);
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("Rows", issue.Message); Assert.Equal(ReportValidationSeverity.Warning, issue.Severity);
        state.SelectValidationIssue(issue); Assert.Same(cell, state.SelectedTableCell);
    }

    /// <summary>缺父、循环、同名父歧义及虚拟根都不能借Other字段制造有效源。</summary>
    [Theory]
    [InlineData("orphan")][InlineData("cycle")][InlineData("ambiguous")][InlineData("virtual")]
    public void UnknownParentDoesNotFallBackToChildSource(string scenario)
    {
        var (state, root, child) = Create(); var page = state.Report.Pages[0]; child.Components.Add(new TextObject { Width = 60, Height = 4, Text = "[Fields.Decoy]" });
        switch (scenario)
        {
            case "orphan": child.ParentBandName = "Missing"; break;
            case "cycle": child.ParentBandName = "Child"; break;
            case "ambiguous": page.Bands.Add(new() { Name = "Root", Kind = ReportBandKind.Data, DataSourceName = "Other" }); break;
            default: root.DataSourceName = null; break;
        }
        state.ValidateReport(); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_SOURCE_UNAVAILABLE");
        Assert.Equal(ReportValidationSeverity.Warning, issue.Severity);
        if (scenario != "virtual") Assert.Null(ReportBandExpressionReferences.GetChildRowOwner(page, child));
    }

    /// <summary>关系元数据也从Rows导航，不能因Other同名关系指向缺字段表而误报。</summary>
    [Fact]
    public void RelatedFieldUsesParentRowSource()
    {
        var (state, _, child) = Create();
        state.Report.DataSources.Add(new() { Name = "Parents", Fields = [new() { Name = "Name" }] });
        state.Report.DataSources.Add(new() { Name = "WrongParents", Fields = [new() { Name = "Decoy" }] });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Rows", ParentDataSourceName = "Parents", ChildColumns = "Id", ParentColumns = "Id" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Other", ParentDataSourceName = "WrongParents", ChildColumns = "Id", ParentColumns = "Id" });
        child.Components.Add(new TextObject { Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }); state.ValidateReport();
        var expected = DesignerExpressionReferences.Check(state.Report, "Rows", "[Fields.Parent.Name]");
        Assert.NotEmpty(expected);
        foreach (var reference in expected) Assert.Contains(state.ValidationIssues, issue => issue.Code == "EXPRESSION_" + reference.Code && issue.Message.Contains(reference.Message, StringComparison.Ordinal));
        Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal) && issue.Message.Contains("WrongParents", StringComparison.Ordinal));
    }

    /// <summary>显式自有数据源的Matrix仍使用Other，不被外层Child父源覆盖；外部同名子带不可借本页归属。</summary>
    [Fact]
    public void IndependentComponentAndForeignBandKeepOwnership()
    {
        var (state, _, child) = Create(); child.Components.Add(new MatrixObject { Width = 60, Height = 12, DataSourceName = "Other",
            RowExpression = "[Fields.Decoy]", ColumnExpression = "[Fields.Decoy]", AggregateKind = MatrixAggregateKind.Count });
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        Assert.Null(ReportBandExpressionReferences.GetChildRowOwner(state.Report.Pages[0], new() { Name = child.Name, Kind = ReportBandKind.Child, ParentBandName = "Root" }));
    }
}

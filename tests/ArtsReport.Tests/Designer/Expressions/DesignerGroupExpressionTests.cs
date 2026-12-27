using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>分组键按实际根数据带行源诊断，不凭组头源名猜测，也不宣称支持通用C#。</summary>
public sealed class DesignerGroupExpressionTests
{
    private static (DesignerState State, ReportBand Header, ReportBand Root) Create()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "Name" }, new() { Name = "Group" }] });
        state.Report.DataSources.Add(new() { Name = "Other", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "Name" }] });
        var page = state.Report.Pages[0]; page.Bands.Clear();
        ReportBand root = new() { Name = "Root", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 10,
            Components = [new TextObject { Width = 60, Height = 8, Expression = "[Fields.Name]" }] };
        ReportBand header = new() { Name = "GroupHeader", Kind = ReportBandKind.GroupHeader, DataSourceName = "Other", GroupExpression = "[Fields.Group]", Height = 10,
            Components = [new TextObject { Width = 60, Height = 8, Text = "GROUP_BEGIN" }] };
        page.Bands.Add(header); page.Bands.Add(root);
        return (state, header, root);
    }

    /// <summary>三种已有字段键写法共用运行归一规则，组头Other源缺Group不应产生误报。</summary>
    [Theory]
    [InlineData("Group")]
    [InlineData("[Group]")]
    [InlineData("[Fields.Group]")]
    public void UsesActualRootSourceNotHeaderSource(string expression)
    {
        var (state, header, root) = Create(); header.GroupExpression = expression;
        Assert.Equal("Group", ReportBandExpressionReferences.GetGroupFieldPath(expression));
        Assert.Same(root, Assert.Single(ReportBandExpressionReferences.GetGroupingDataBands(state.Report.Pages[0])));
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>根源缺字段的问题定位组头GroupExpression，修正后旧目标撤下。</summary>
    [Fact]
    public void MissingKeyLocatesHeaderAndInvalidatesAfterEdit()
    {
        var (state, header, _) = Create(); header.GroupExpression = "Missing";
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("GroupExpression/根数据带/Root", issue.Path);
        Assert.Contains("源 Rows", issue.Message);
        Assert.Equal(header.Id, issue.ObjectId);
        state.SelectReport(); state.SelectValidationIssue(issue);
        Assert.Same(header, state.SelectedBand); Assert.Null(state.SelectedComponent);
        header.GroupExpression = "Group"; state.MarkChanged();
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedBand);
    }

    /// <summary>多根数据带逐一检查实际源，明确警告组头自身源名不限定作用域，不只检查首个源。</summary>
    [Fact]
    public void MultipleRootContextsAreAllChecked()
    {
        var (state, header, _) = Create();
        state.Report.Pages[0].Bands.Add(new() { Name = "SecondRoot", Kind = ReportBandKind.Data, DataSourceName = "Other", Height = 10 });
        state.ValidateReport();
        Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_GROUP_MULTIPLE_CONTEXTS");
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("SecondRoot", issue.Path); Assert.Contains("源 Other", issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(header, state.SelectedBand);
    }

    /// <summary>嵌套明细和无源虚拟根不提供分组键上下文；不借组头已有源名伪装有行。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetailAndVirtualRootsAreNotGuessed(bool detail)
    {
        var (state, _, root) = Create();
        if (detail) root.ParentBandName = "AbsentParent";
        else root.DataSourceName = null;
        state.ValidateReport();
        Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_GROUP_CONTEXT_UNAVAILABLE");
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
    }

    /// <summary>组尾键不参与运行分组，复杂组头键仅提示语法待验证，不强套文本表达式或参数检查。</summary>
    [Fact]
    public void UnsupportedHeaderAndIgnoredFooterRespectRuntimeScope()
    {
        var (state, header, _) = Create(); header.GroupExpression = "Upper([Fields.Missing])";
        state.Report.Pages[0].Bands.Add(new() { Name = "Footer", Kind = ReportBandKind.GroupFooter, GroupHeaderName = header.Name,
            GroupExpression = "MissingFooter", Height = 10 });
        state.ValidateReport();
        Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_BAND_SYNTAX_UNVERIFIED");
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
    }

    /// <summary>正式受控JSON预览按Rows的两个键输出两个组，即使组头声明Other；并非只验证静态诊断。</summary>
    [Fact]
    public async Task RealPreviewGroupsByRootRowValues()
    {
        var (state, _, _) = Create();
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"Name":"ROW_A","Group":"A"},{"Name":"ROW_B","Group":"B"}],"Other":[{"Name":"WRONG_OTHER"}]}}"""));
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "GROUP_BEGIN").Count);
        Assert.Contains("ROW_A", html); Assert.Contains("ROW_B", html);
        Assert.DoesNotContain("WRONG_OTHER", html);
    }
}

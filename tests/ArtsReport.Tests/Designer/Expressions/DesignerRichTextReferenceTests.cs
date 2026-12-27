using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>富文本预览前引用诊断与实际求值边界一致，静态Content不是整段C#。</summary>
public sealed class DesignerRichTextReferenceTests
{
    private static (DesignerState State, RichTextObject Rich) Create(bool rtf)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Name" }] });
        RichTextObject rich = new() { Name = "RichReferences", Width = 80, Height = 15, IsRtf = rtf };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 25,
            Components = [new ContainerObject { Width = 90, Height = 20, Components = [rich] }] });
        return (state, rich);
    }

    /// <summary>HTML/RTF字段及参数缺失都保留实际第二片段和UTF-16原Content起点，并能选择真实组件。</summary>
    [Theory]
    [InlineData(false, false)][InlineData(false, true)][InlineData(true, false)][InlineData(true, true)]
    public void MissingReferenceLocatesRawFragment(bool rtf, bool parameter)
    {
        var (state, rich) = Create(rtf); string bad = parameter ? "[Parameters.NotDefined]" : "[Fields.Missing]";
        rich.Content = (rtf ? "{\\rtf1 " : "<b>") + "🙂O'Reilly[Fields.Name]中间" + bad + (rtf ? "}" : "</b>");
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == (parameter ? "EXPRESSION_PARAMETER_NOT_FOUND" : "EXPRESSION_FIELD_NOT_FOUND"));
        Assert.Contains($"Content/表达式2/字符{rich.Content.IndexOf(bad, StringComparison.Ordinal) + 1}", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(rich, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>显式Expression覆盖错误Content时只检查生效入口，不重复诊断正文。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void ExplicitExpressionOverridesContent(bool rtf)
    {
        var (state, rich) = Create(rtf); rich.Content = "[Fields.Missing] [Parameters.NotDefined]"; rich.Expression = "[Fields.Name]";
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>HTML/纯文本正文中的字面量、注释及未闭合尾部沿用运行边界，不部分扫描保护区。</summary>
    [Theory]
    [InlineData("前缀[\"[Fields.Missing]\"]")]
    [InlineData("[Upper(/* [Fields.Missing] */ [Fields.Name])]")]
    [InlineData("[Fields.Name] 未闭合 [Fields.Missing")]
    public void HtmlProtectedCodeAndUnclosedTailAreNotFalsePositives(string content)
    {
        var (state, rich) = Create(false); rich.Content = content;
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>RTF只检查原正则实际匹配的内层字段，不误查外层Parameters文本。</summary>
    [Fact]
    public void RtfUsesRuntimeInnerBracketPolicy()
    {
        var (state, rich) = Create(true); rich.Content = "{\\rtf1 [Parameters.NotDefined([Fields.Name])]}";
        state.ValidateReport(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        rich.Content = "{\\rtf1 [Upper([Fields.Missing])]}"; state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains($"Content/表达式1/字符{rich.Content.IndexOf("[Fields", StringComparison.Ordinal) + 1}", issue.Path);
    }

    /// <summary>RTF查找与替换使用同一边界、顺序和源位置，不重写未闭合尾部或空方括号。</summary>
    [Fact]
    public void RtfFindAndReplaceShareExactMatches()
    {
        const string source = "{\\rtf1 [] [Outer([Fields.Name])] [Parameters.P] [unclosed}";
        var found = ReportRtfExpressionParser.Find(source); List<(string Expression, int Index, int Length)> visited = [];
        string replaced = ReportRtfExpressionParser.Replace(source, match => { visited.Add(match); return "值"; });
        Assert.Equal(found, visited); Assert.Equal(2, found.Count);
        Assert.Equal("[Fields.Name]", found[0].Expression); Assert.Equal("[Parameters.P]", found[1].Expression);
        Assert.Equal("{\\rtf1 [] [Outer(值)] 值 [unclosed}", replaced);
    }

    /// <summary>元数据中未知行上下文仍只提示，不能凭页眉的源名承诺有当前业务行。</summary>
    [Fact]
    public void NonDataBandRemainsAdvisory()
    {
        var (state, rich) = Create(false); state.Report.Pages[0].Bands[0].Kind = ReportBandKind.PageHeader;
        rich.Content = "[Fields.Missing]"; state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Equal(ArtsReport.Designer.Abstractions.ReportValidationSeverity.Warning, issue.Severity);
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
    }
}

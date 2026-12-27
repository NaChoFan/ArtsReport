using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>正文诊断和实际布局共享完整表达式边界，静态引号、字面量与自定义分隔符不误判。</summary>
public sealed class DesignerInlineExpressionTests
{
    private static (DesignerState State, ReportBand Band) Create()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[{\"Name\":\"示例\"}]", Fields = [new() { Name = "Name" }] });
        var band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.DataSourceName = "Rows";
        band.Components.Clear();
        state.SelectBand(band);
        return (state, band);
    }

    /// <summary>边界解析沿用运行时历史规则，空配置/坏配置回退，不擅自裁剪有效空格。</summary>
    [Theory]
    [InlineData(null, "[", "]")]
    [InlineData("", "[", "]")]
    [InlineData("[", "[", "]")]
    [InlineData(",]", "[", "]")]
    [InlineData("[,", "[", "]")]
    [InlineData("{,}", "{", "}")]
    [InlineData("<%,%>", "<%", "%>")]
    [InlineData("|,|", "|", "|")]
    [InlineData(" [,] ", " [", "] ")]
    public void DelimiterPolicyMatchesRuntime(string? setting, string open, string close) =>
        Assert.Equal((open, close), ReportTextExpressionParser.ResolveDelimiters(setting));

    /// <summary>正文静态撇号不遮蔽后续字段；路径保留实际正文片段与字符位置。</summary>
    [Theory]
    [InlineData("[,]")]
    [InlineData("{,}")]
    [InlineData("<%,%>")]
    [InlineData("|,|")]
    public void LocatesInlineReferenceAfterStaticApostrophe(string brackets)
    {
        var (state, band) = Create();
        var (open, close) = ReportTextExpressionParser.ResolveDelimiters(brackets);
        TextObject text = new() { Width = 70, Height = 8, Brackets = brackets, Text = $"O'Reilly：{open}Fields.Missing{close}" };
        band.Components.Add(text);
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("Text/表达式1/字符10", issue.Path);
        state.SelectValidationIssue(issue);
        Assert.Same(text, state.SelectedComponent);
    }

    /// <summary>正文内字符串或注释中的字段示例不是真实引用，未闭合尾部不被部分求值或诊断。</summary>
    [Theory]
    [InlineData("示例：[\"[Fields.Missing]\"]")]
    [InlineData("[Upper(/* [Fields.Missing] */ [Fields.Name])]")]
    [InlineData("[Fields.Name] 未闭合 [Fields.Missing")]
    public void ProtectedCodeAndUnclosedTailFollowRuntime(string text)
    {
        var (state, band) = Create();
        band.Components.Add(new TextObject { Width = 70, Height = 8, Text = text });
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>显式Expression覆盖正文，关闭表达式则两个入口均不诊断。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitExpressionAndDisabledPolicyAreRespected(bool disabled)
    {
        var (state, band) = Create();
        band.Components.Add(new TextObject { Width = 70, Height = 8, Text = "[Fields.Missing]", Expression = "[Fields.Name]", AllowExpressions = !disabled });
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
    }

    /// <summary>表格正文使用默认方括号，问题选择真实单元格；内层字段不消耗正文表达式序号。</summary>
    [Fact]
    public void TableInlineExpressionLocatesCellAndOuterSequence()
    {
        var (state, band) = Create();
        TableCell cell = new() { Text = "[Fields.Name] [Upper([Fields.Missing])]" };
        TableObject table = new() { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [cell] }] };
        band.Components.Add(table);
        state.ValidateReport();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_FIELD_NOT_FOUND");
        Assert.Contains("行1/列1/Text/表达式2/", issue.Path);
        state.SelectValidationIssue(issue);
        Assert.Same(cell, state.SelectedTableCell);
    }

    /// <summary>自定义分隔符的诊断与正式准备/HTML预览使用同一行数据，不按设计占位证明运行正确。</summary>
    [Theory]
    [InlineData("{,}")]
    [InlineData("<%,%>")]
    [InlineData("|,|")]
    public async Task CustomDelimiterWorksThroughRealPreview(string brackets)
    {
        var (state, band) = Create();
        var (open, close) = ReportTextExpressionParser.ResolveDelimiters(brackets);
        band.Components.Add(new TextObject { Width = 70, Height = 8, Brackets = brackets, Text = $"姓名：{open}Fields.Name{close}" });
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code.StartsWith("EXPRESSION_", StringComparison.Ordinal));
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("姓名：示例", html);
        Assert.DoesNotContain("Fields.Name", html);
    }
}

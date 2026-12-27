using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Scripting;

/// <summary>特殊参数内部名的精确声明与试算子集区分；推荐合法Name和显示名，不自动改宿主传参键。</summary>
public sealed class SpecialParameterBindingTests
{
    /// <summary>原子中已定义的特殊名字不能截成前缀再报未定义。</summary>
    [Theory]
    [InlineData("阈值(元)")][InlineData("折扣 比例")][InlineData("金额-优惠")][InlineData("单价/元")]
    public void DeclaredSpecialParameterGetsBoundaryHint(string name)
    {
        var report = Create(name); var issue = Assert.Single(DesignerExpressionReferences.Check(report, null, $"[Parameters.{name}]"));
        Assert.Equal("PARAMETER_SAMPLE_IDENTIFIER_UNSUPPORTED", issue.Code); Assert.False(issue.IsError);
        Assert.Contains("DisplayName", issue.Message); Assert.Equal("Parameters." + name, issue.Reference);
    }

    /// <summary>精确匹配的是参数完整路径，不按特殊叶名跨父节点猜测。</summary>
    [Fact]
    public void NestedSpecialParameterUsesFullPath()
    {
        ReportDocument report = new() { Parameters = [new() { Name = "Group", Parameters = [new() { Name = "阈值(元)" }] }] };
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, null, "[Parameters.Group.阈值(元)]"));
        Assert.Equal("PARAMETER_SAMPLE_IDENTIFIER_UNSUPPORTED", issue.Code); Assert.Equal("Parameters.Group.阈值(元)", issue.Reference);
    }

    /// <summary>代码区保护和去重保持，特殊名内部的Fields样式不能冒充字段，真实未知参数仍报错。</summary>
    [Fact]
    public void AtomicReferenceDoesNotExposeEmbeddedFieldOrLiteral()
    {
        var report = Create("阈值(Fields.Amount)");
        Assert.Empty(DesignerExpressionReferences.Check(report, null, "\"[Parameters.阈值(Fields.Amount)]\" /* [Parameters.阈值(Fields.Amount)] */"));
        var issues = DesignerExpressionReferences.Check(report, null, "[Parameters.阈值(Fields.Amount)] + [Parameters.阈值(Fields.Amount)] + [Parameters.Missing]");
        Assert.Equal(2, issues.Count); Assert.Single(issues, item => item.Code == "PARAMETER_SAMPLE_IDENTIFIER_UNSUPPORTED");
        Assert.Single(issues, item => item.Code == "PARAMETER_NOT_FOUND");
    }

    /// <summary>安全试算拒绝特殊内部名但给出可操作建议，不放宽任意脚本或默认类型策略。</summary>
    [Fact]
    public async Task SpecialNameDoesNotExpandSampleGrammar()
    {
        var sample = await DesignerExpressionSample.EvaluateAsync(Create("阈值(元)"), null, "[Parameters.阈值(元)]", "{}");
        Assert.False(sample.Succeeded); Assert.Contains("DisplayName", sample.Error);
    }

    /// <summary>默认风险提取要使用同一精确原子，不能把特殊名误当已存在的同前缀参数。</summary>
    [Fact]
    public void DefaultRiskDoesNotReadAnotherPrefixParameter()
    {
        var report = Create("阈值(元)"); report.Parameters.Add(new() { Name = "阈值", DataType = "Decimal", DefaultValue = "不可回显的值" });
        Assert.Empty(DesignerExpressionReferences.DescribeDefaultParameterRisks(report, "[Parameters.阈值(元)]"));
        report.Parameters[0].DataType = "Decimal";
        report.Parameters[0].DefaultValue = "不可回显的值";
        var special = Assert.Single(DesignerExpressionReferences.DescribeDefaultParameterRisks(report, "[Parameters.阈值(元)]"));
        Assert.Equal("Parameters.阈值(元)", special.Reference); Assert.DoesNotContain("不可回显", special.Message);
        Assert.Equal(2, DesignerExpressionReferences.DescribeDefaultParameterRisks(report, "[Parameters.阈值(元)] + [Parameters.阈值]").Count);
    }

    /// <summary>合法内部Name配业务显示名生成正确候选，模板String默认值试算和显式typed预览均走原入口。</summary>
    [Fact]
    public async Task LegalInternalNameAndDisplayNameReachPreview()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); state.Report.Parameters = Create("Threshold").Parameters;
        state.Report.Parameters[0].DisplayName = "阈值(元)"; var page = state.Report.Pages[0]; page.Bands.Clear();
        var item = Assert.Single(DesignerExpressionCatalog.Build(state.Report, null), candidate => candidate.Category == "参数");
        Assert.Contains("阈值(元)", item.Name); Assert.Equal("[Parameters.Threshold]", item.Snippet);
        Assert.Empty(DesignerExpressionReferences.Check(state.Report, null, item.Snippet));
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, null, item.Snippet, "{}"); Assert.True(sample.Succeeded, sample.Error); Assert.Equal("3", sample.DisplayValue);
        page.Bands.Add(new() { Kind = ReportBandKind.PageHeader, Height = 20, Components = [new TextObject { Name = "ParameterText", Expression = item.Snippet, Width = 60, Height = 8 }] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"parameters":{"Threshold":4},"dataSources":{}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var displayed = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>());
        Assert.Equal("4", System.Net.WebUtility.HtmlDecode(displayed.Groups["value"].Value));
    }

    private static ReportDocument Create(string name) => new() { Parameters = [new() { Name = name, DataType = "String", DefaultValue = "3" }] };
}

using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>验证设计期诊断只使用当前架构，不误报字面量、不猜测关系或其他源。</summary>
public sealed class DesignerExpressionReferenceTests
{
    private static ReportDocument Report()
    {
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Rows", Fields = [new() { Name = "Amount", DataType = "Decimal" },
            new() { Name = "City", Path = "Customer.City" }, new() { Name = "Secret", Enabled = false }] });
        report.DataSources.Add(new() { Name = "Other", Fields = [new() { Name = "Missing" }] });
        report.Parameters.Add(new() { Name = "Year" });
        return report;
    }

    /// <summary>显式引用按所属表校验，兼容旧式和带点号的表名，不借用宿主带同名字段。</summary>
    /// <returns>完成设计期引用检查和单行试算的任务。</returns>
    [Fact]
    public async Task QualifiedNamesSelectTheirOwnSchemaAndSample()
    {
        var report = Report();
        report.DataSources.Add(new() { Name = "Rows.明细", Fields = [new() { Name = "数量", DataType = "Decimal" }] });
        Assert.Empty(DesignerExpressionReferences.Check(report, null, "[Other.Missing] + [Rows.Amount]"));
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Other",
            "[Rows.Missing] + [Rows.Missing] + [Fields.Missing] + \"[Rows.Secret]\""));
        Assert.Equal("FIELD_NOT_FOUND", issue.Code);
        Assert.Equal("Rows.Missing", issue.Reference);
        Assert.Equal("FIELD_DISABLED", Assert.Single(DesignerExpressionReferences.Check(report, "Other", "[Rows.Secret]")).Code);
        var sample = await DesignerExpressionSample.EvaluateAsync(report, "Rows.明细", "[Rows.明细.数量] + 1", """{"数量":3}""");
        Assert.True(sample.Succeeded, sample.Error);
        Assert.Equal("4", sample.DisplayValue);
        Assert.False((await DesignerExpressionSample.EvaluateAsync(report, "Rows", "[Rows.明细.数量]", """{"数量":3}""")).Succeeded);
    }

    /// <summary>大小写与完整声明路径遵循运行时字段规则。</summary>
    [Theory]
    [InlineData("[Fields.amount] + [Parameters.YEAR]")]
    [InlineData("Upper([Fields.City])")]
    [InlineData("[Fields.Customer.City]")]
    [InlineData("Upper(\"[Fields.Unknown]\") /* [Parameters.Unknown] */")]
    public void KnownReferencesAndProtectedLiteralsHaveNoIssues(string expression) =>
        Assert.Empty(DesignerExpressionReferences.Check(Report(), "Rows", expression));

    /// <summary>不同源的同名字段不能掩盖当前行的缺失字段。</summary>
    [Theory]
    [InlineData("[Fields.Missing]", "FIELD_NOT_FOUND")]
    [InlineData("[Fields.Secret]", "FIELD_DISABLED")]
    [InlineData("[Parameters.Missing]", "PARAMETER_NOT_FOUND")]
    public void ReportsDefiniteErrors(string expression, string code)
    {
        var issue = Assert.Single(DesignerExpressionReferences.Check(Report(), "Rows", expression));
        Assert.Equal(code, issue.Code);
        Assert.True(issue.IsError);
    }

    /// <summary>关系路径无法仅凭当前表判断，必须标明未验证而不是错误。</summary>
    [Fact]
    public void UnknownRelatedPathIsAdvisory()
    {
        var issue = Assert.Single(DesignerExpressionReferences.Check(Report(), "Rows", "[Fields.Parent.Title]"));
        Assert.Equal("RELATED_FIELD_UNVERIFIED", issue.Code);
        Assert.False(issue.IsError);
    }

    /// <summary>无绑定和禁用源均不允许误用其他源的架构。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Absent")]
    [InlineData("Other")]
    public void MissingBindingIsExplicit(string? source)
    {
        var report = Report();
        report.DataSources[1].Enabled = false;
        Assert.Equal("FIELD_SOURCE_UNAVAILABLE", Assert.Single(DesignerExpressionReferences.Check(report, source, "[Fields.Amount]")).Code);
    }

    /// <summary>同一引用重复出现时仅列一条问题，插值孔内真实引用仍被检查。</summary>
    [Fact]
    public void DeduplicatesButChecksInterpolationHoles()
    {
        Assert.Single(DesignerExpressionReferences.Check(Report(), "Rows", "[Fields.Missing] + [fields.missing]"));
        Assert.Equal("FIELD_NOT_FOUND", Assert.Single(DesignerExpressionReferences.Check(Report(), "Rows", "$\"{[Fields.Missing]}\"")).Code);
    }

    /// <summary>候选插入的路径必须与JSON/对象解析器的唯一短名政策一致。</summary>
    [Fact]
    public void AmbiguousLeafCandidatesUseFullPaths()
    {
        var report = Report();
        report.DataSources[0].Fields.Add(new() { Name = "City", Path = "Hospital.City" });
        Assert.Equal("FIELD_AMBIGUOUS", Assert.Single(DesignerExpressionReferences.Check(report, "Rows", "[Fields.City]")).Code);
        var fields = DesignerExpressionCatalog.Build(report, "Rows");
        Assert.Contains(fields, item => item.Snippet == "[Rows.Customer.City]");
        Assert.Contains(fields, item => item.Snippet == "[Rows.Hospital.City]");
        Assert.DoesNotContain(fields, item => item.Snippet == "[Rows.City]");
        Assert.Empty(DesignerExpressionReferences.Check(report, "Rows", "[Fields.Hospital.City]"));
    }
}

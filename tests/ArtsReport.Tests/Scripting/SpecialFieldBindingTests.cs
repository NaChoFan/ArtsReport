using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Scripting;

/// <summary>带单位等特殊字符的业务键通过内部名映射绑定，不把安全试算边界误报为字段缺失。</summary>
public sealed class SpecialFieldBindingTests
{
    /// <summary>仅原子方括号内精确声明的特殊名称给出试算边界提示，不截取前缀判缺失。</summary>
    [Theory]
    [InlineData("金额(元)")]
    [InlineData("单价/元")]
    [InlineData("病人 姓名")]
    [InlineData("金额-优惠")]
    public void DeclaredSpecialNameIsNotReportedMissing(string name)
    {
        ReportDocument report = CreateReport(name);
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Rows", $"[Fields.{name}] + 1"));
        Assert.Equal("FIELD_SAMPLE_IDENTIFIER_UNSUPPORTED", issue.Code);
        Assert.False(issue.IsError);
        Assert.Contains("Path", issue.Message);
    }

    /// <summary>特殊字段仍服从禁用政策；不能用语法提示掩盖确定不可用的字段。</summary>
    [Fact]
    public void DisabledSpecialFieldRemainsError()
    {
        var report = CreateReport("金额(元)"); report.DataSources[0].Fields[0].Enabled = false;
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Rows", "[Fields.金额(元)]"));
        Assert.Equal("FIELD_DISABLED", issue.Code); Assert.True(issue.IsError);
    }

    /// <summary>字面量和注释保持保护，未声明的普通字段仍报错，重复特殊引用只提示一次。</summary>
    [Fact]
    public void CodeProtectionAndOtherReferencesRemainIntact()
    {
        var report = CreateReport("金额(元)");
        Assert.Empty(DesignerExpressionReferences.Check(report, "Rows", "\"[Fields.金额(元)]\" /* [Fields.金额(元)] */"));
        var issues = DesignerExpressionReferences.Check(report, "Rows", "[Fields.金额(元)] + [Fields.金额(元)] + [Fields.Missing]");
        Assert.Equal(2, issues.Count);
        Assert.Contains(issues, item => item.Code == "FIELD_NOT_FOUND" && item.Reference == "Fields.Missing");
        Assert.Single(issues, item => item.Code == "FIELD_SAMPLE_IDENTIFIER_UNSUPPORTED");
    }

    /// <summary>有提示时试算明确拒绝，不因正式引擎可能读取直接键就扩大安全子集。</summary>
    [Fact]
    public async Task SpecialIdentifierTrialHasActionableBoundary()
    {
        var result = await DesignerExpressionSample.EvaluateAsync(CreateReport("金额(元)"), "Rows", "[Fields.金额(元)] + 1", "{\"金额(元)\":3}");
        Assert.False(result.Succeeded); Assert.Contains("Path", result.Error);
    }

    /// <summary>特殊物理Path也可精确识别，且键内类似参数的片段不能冒充独立参数引用。</summary>
    [Fact]
    public void PhysicalPathAndEmbeddedReferenceAreAtomic()
    {
        var report = CreateReport("Amount"); report.DataSources[0].Fields[0].Path = "金额(Parameters.Fake)";
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Rows", "[Fields.金额(Parameters.Fake)]"));
        Assert.Equal("FIELD_SAMPLE_IDENTIFIER_UNSUPPORTED", issue.Code);
        Assert.Equal("Fields.金额(Parameters.Fake)", issue.Reference);
    }

    /// <summary>重名、缺源和真实其他参数错误不被特殊键提示掩盖。</summary>
    [Fact]
    public void SourceAmbiguityAndParameterErrorsRemainErrors()
    {
        var report = CreateReport("金额(元)");
        report.DataSources[0].Fields.Add(new() { Name = "金额(元)", Path = "Other.Amount" });
        Assert.Equal("FIELD_AMBIGUOUS", Assert.Single(DesignerExpressionReferences.Check(report, "Rows", "[Fields.金额(元)]")).Code);
        report.DataSources[0].Enabled = false;
        Assert.Contains(DesignerExpressionReferences.Check(report, "Rows", "[Fields.金额(元)]"), item => item.Code == "FIELD_SOURCE_UNAVAILABLE" && item.IsError);
        report.DataSources[0].Enabled = true;
        Assert.Contains(DesignerExpressionReferences.Check(report, "Rows", "[Fields.金额(元)] + [Parameters.Missing]"), item => item.Code == "PARAMETER_NOT_FOUND" && item.IsError);
    }

    /// <summary>合法内部名保留物理路径，可从候选进入类型化脱敏JSON算术试算。</summary>
    [Fact]
    public async Task LegalNameWithPhysicalPathCanBeSampled()
    {
        var report = CreateReport("Amount"); var source = report.DataSources[0]; var field = source.Fields[0]; field.Path = "金额(元)";
        string expression = DesignerExpressionCatalog.FieldSnippet(source, field) + " + 1";
        Assert.Equal("[Rows.Amount] + 1", expression);
        Assert.Empty(DesignerExpressionReferences.Check(report, "Rows", expression));
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", expression, "{\"金额(元)\":3}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("4", result.DisplayValue);
    }

    /// <summary>同一映射从真实字段插入到显式预览数据和完整HTML，实际正文必须为4而非空白或提示。</summary>
    [Fact]
    public async Task MappedInsertionReachesCompletePreview()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        var source = CreateReport("Amount").DataSources[0]; var field = source.Fields[0]; field.Path = "金额(元)";
        state.Report.DataSources.Add(source); ReportBand band = new() { Kind = ReportBandKind.Data, Height = 25 };
        page.Bands.Add(band); state.SelectBand(band); state.AddDataFieldText(source, field);
        var text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal("Rows", band.DataSourceName);
        state.CaptureEditSnapshot(); text.Expression += " + 1"; state.MarkChanged();
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"金额(元)":3}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var displayed = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>());
        Assert.Equal(4m, decimal.Parse(System.Net.WebUtility.HtmlDecode(displayed.Groups["value"].Value), NumberStyles.Number, CultureInfo.InvariantCulture));
    }

    private static ReportDocument CreateReport(string name) => new() { DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql,
        Query = "不得执行", Fields = [new() { Name = name, DataType = "Decimal" }] }] };
}

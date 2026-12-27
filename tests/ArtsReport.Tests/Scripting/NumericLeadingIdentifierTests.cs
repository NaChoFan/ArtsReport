using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>数字开头根名不在现有算术引用子集，必须明确提示，不能将算术空结果冒充成功。</summary>
public sealed class NumericLeadingIdentifierTests
{
    /// <summary>已定义数字根字段可诊断为子集边界，而不是保证其算术可执行。</summary>
    [Theory]
    [InlineData("1Amount")][InlineData("２Amount")][InlineData("123")]
    public void NumericRootFieldGetsBoundaryHint(string name)
    {
        var report = Report(name); var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Rows", $"[Fields.{name}] + 1"));
        Assert.Equal("FIELD_SAMPLE_IDENTIFIER_UNSUPPORTED", issue.Code); Assert.False(issue.IsError);
    }

    /// <summary>参数使用同一根名边界，不能因为声明存在就给算术放行。</summary>
    [Theory]
    [InlineData("1Limit")][InlineData("２Limit")][InlineData("123")]
    public void NumericRootParameterGetsBoundaryHint(string name)
    {
        ReportDocument report = new() { Parameters = [new() { Name = name, DefaultValue = "3" }] };
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, null, $"[Parameters.{name}] + 1"));
        Assert.Equal("PARAMETER_SAMPLE_IDENTIFIER_UNSUPPORTED", issue.Code); Assert.False(issue.IsError);
    }

    /// <summary>实际安全样例不能在根名未被算术正确读取时返回成功的空字符串。</summary>
    [Fact]
    public async Task NumericRootSampleIsExplicitlyRefused()
    {
        var sample = await DesignerExpressionSample.EvaluateAsync(Report("1Amount"), "Rows", "[Fields.1Amount] + 1", "{\"1Amount\":3}");
        Assert.False(sample.Succeeded); Assert.Contains("内部Name", sample.Error);
    }

    /// <summary>只有根首字符受限；合法根后的数字段依然能按真实完整点号键参与试算。</summary>
    [Fact]
    public async Task NumericLaterSegmentRemainsSupported()
    {
        var report = Report("Root.1Amount"); const string expression = "[Fields.Root.1Amount] + 1";
        Assert.Empty(DesignerExpressionReferences.Check(report, "Rows", expression));
        var sample = await DesignerExpressionSample.EvaluateAsync(report, "Rows", expression, "{\"Root.1Amount\":3}");
        Assert.True(sample.Succeeded, sample.Error); Assert.Equal("4", sample.DisplayValue);
    }

    /// <summary>嵌套数字参数叶的完整根合法，实际typed参数袋算术仍得到4，不涉及默认值自动转换。</summary>
    [Fact]
    public void NumericNestedParameterUsesTypedBag()
    {
        ReportDocument report = new() { Parameters = [new() { Name = "Root", Parameters = [new() { Name = "1Limit" }] }] };
        const string expression = "[Parameters.Root.1Limit] + 1"; Assert.Empty(DesignerExpressionReferences.Check(report, null, expression));
        ReportExecutionContext context = new(); context.Parameters.Set("Root.1Limit", 3m);
        Assert.Equal(4m, Convert.ToDecimal(new BasicReportExpressionEvaluator().Evaluate(expression, new() { ExecutionContext = context })));
    }

    /// <summary>数字物理键保留在Path；合法内部Name的候选/试算/字段插入和完整预览仍给出实际值4。</summary>
    [Fact]
    public async Task LegalAliasForNumericPhysicalKeyReachesPreview()
    {
        DesignerState state = new(); state.Report.DataSources = Report("Amount").DataSources; var source = state.Report.DataSources[0]; var field = source.Fields[0]; field.Path = "1Amount";
        var page = state.Report.Pages[0]; page.Bands.Clear(); ReportBand band = new() { Kind = ReportBandKind.Data, Height = 25 }; page.Bands.Add(band); state.SelectBand(band);
        state.AddDataFieldText(source, field); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        state.CaptureEditSnapshot(); text.Expression += " + 1"; state.MarkChanged();
        Assert.Equal("[Rows.Amount] + 1", text.Expression); Assert.Equal("Rows", band.DataSourceName);
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", text.Expression, "{\"1Amount\":3}"); Assert.True(sample.Succeeded, sample.Error); Assert.Equal("4", sample.DisplayValue);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"1Amount":3}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var displayed = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>());
        Assert.Equal("4", System.Net.WebUtility.HtmlDecode(displayed.Groups["value"].Value));
    }

    /// <summary>边界提示不能掩盖数字字段已禁用的确定错误。</summary>
    [Fact]
    public void DisabledNumericFieldRemainsError()
    {
        var report = Report("1Amount"); report.DataSources[0].Fields[0].Enabled = false;
        var issue = Assert.Single(DesignerExpressionReferences.Check(report, "Rows", "[Fields.1Amount]")); Assert.Equal("FIELD_DISABLED", issue.Code); Assert.True(issue.IsError);
    }

    /// <summary>没有声明的数字名称仍报真实缺失，而不是假称它已存在但语法不支持。</summary>
    [Theory]
    [InlineData("[Fields.1Missing]", "FIELD_NOT_FOUND")][InlineData("[Parameters.1Missing]", "PARAMETER_NOT_FOUND")]
    public void UnknownNumericNameIsStillMissing(string expression, string code)
    {
        var issue = Assert.Single(DesignerExpressionReferences.Check(Report("Amount"), "Rows", expression)); Assert.Equal(code, issue.Code); Assert.True(issue.IsError);
    }

    private static ReportDocument Report(string name) => new() { DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [new() { Name = name, DataType = "Decimal" }] }] };
}

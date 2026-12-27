using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>中文候选引用必须能进入原基础算术，不扩大任意脚本或默认参数类型行为。</summary>
public sealed class UnicodeArithmeticBindingTests
{
    /// <summary>Unicode字母/数字的字段、参数与点号路径使用实际值；保留原普通短字段入口。</summary>
    [Theory]
    [InlineData("[Fields.金额] + 1", "13.5")]
    [InlineData("[Fields.客户.金额] * 2", "6")]
    [InlineData("[Parameters.倍率] + 1", "3")]
    [InlineData("[Fields.金额] * [Parameters.倍率]", "25")]
    [InlineData("[金额] + 1", "13.5")]
    [InlineData("[Parameters.分组.倍率] + 1", "4")]
    [InlineData("[Fields.金额２] + 1", "5")]
    [InlineData("[Fields.Δ2] * 2", "8")]
    public void UnicodeReferencesParticipateInArithmetic(string expression, string expected)
    {
        ReportExecutionContext context = new() { CurrentRow = new(new Dictionary<string, object?> { ["金额"] = 12.5m, ["客户.金额"] = 3m, ["金额２"] = 4m, ["Δ2"] = 4m }) };
        context.Parameters.Set("倍率", 2m); context.Parameters.Set("分组.倍率", 3m);
        object? result = new BasicReportExpressionEvaluator().Evaluate(expression, new() { ExecutionContext = context });
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Convert.ToDecimal(result, CultureInfo.InvariantCulture));
    }

    /// <summary>中文字段候选、引用检查与显式脱敏JSON试算同义，不只验证直接读取。</summary>
    [Fact]
    public async Task ChineseCandidateAndExplicitSampleAgree()
    {
        ReportDataField field = new() { Name = "金额", DataType = "Decimal" };
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [field] };
        ReportDocument report = new() { DataSources = [source] };
        string expression = DesignerExpressionCatalog.FieldSnippet(source, field) + " + 2";
        Assert.Equal("[Rows.金额] + 2", expression); Assert.Empty(DesignerExpressionReferences.Check(report, "Rows", expression));
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", expression, "{\"金额\":12.5}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("14.5", result.DisplayValue);
    }

    /// <summary>扩展字符匹配不破坏代码区保护；字面量与字段值中像中文引用的文字都不再次解释。</summary>
    [Fact]
    public void ChineseLiteralAndInsertedTextRemainLiteral()
    {
        ReportExecutionContext context = new() { CurrentRow = new(new Dictionary<string, object?> { ["说明"] = "[Fields.金额]", ["金额"] = 99m }) };
        BasicReportExpressionEvaluator evaluator = new(); ExpressionEvaluationOptions options = new() { ExecutionContext = context };
        Assert.Equal("[Fields.金额]X", evaluator.Evaluate("'[Fields.金额]' + 'X'", options));
        Assert.Equal("[Fields.金额]X", evaluator.Evaluate("[Fields.说明] + 'X'", options));
    }

    /// <summary>中文完整点号键和参数命名空间仍明确分开，不能按行中的Parameters形状偷换参数。</summary>
    [Fact]
    public void UnicodeParameterDoesNotBorrowSameNamedField()
    {
        ReportExecutionContext context = new() { CurrentRow = new(new Dictionary<string, object?> { ["Parameters.倍率"] = 99m }) };
        context.Parameters.Set("倍率", 2m); ExpressionEvaluationOptions options = new() { ExecutionContext = context }; BasicReportExpressionEvaluator evaluator = new();
        Assert.Equal(3m, Convert.ToDecimal(evaluator.Evaluate("[Parameters.倍率] + 1", options)));
        Assert.Equal(100m, Convert.ToDecimal(evaluator.Evaluate("[Fields.Parameters.倍率] + 1", options)));
    }

    /// <summary>中文Path元数据与单条嵌套JSON沿正式解析器绑定，算术读取唯一短名别名。</summary>
    [Fact]
    public async Task NestedChinesePathSampleUsesDeclaredBinding()
    {
        ReportDocument report = new() { DataSources = [new() { Name = "Rows", Fields = [new() { Name = "金额", Path = "客户.金额", DataType = "Decimal" }] }] };
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", "[Fields.金额] + 1", "{\"客户\":{\"金额\":3}}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("4", result.DisplayValue);
    }

    /// <summary>真实字段插入自动绑定数据带，编辑算术后显式传数值参数和中文JSON字段，完整HTML输出25。</summary>
    [Fact]
    public async Task FieldInsertionToCompletePreviewUsesChineseArithmetic()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        ReportDataField field = new() { Name = "金额", DataType = "Decimal" };
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [field] };
        state.Report.DataSources.Add(source); state.Report.Parameters.Add(new() { Name = "倍率", DataType = "Decimal" });
        ReportBand band = new() { Kind = ReportBandKind.Data, Height = 25 }; page.Bands.Add(band); state.SelectBand(band);
        state.AddDataFieldText(source, field); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("Rows", band.DataSourceName);
        state.CaptureEditSnapshot(); text.Expression = DesignerExpressionCatalog.FieldSnippet(source, field) + " * [Parameters.倍率]"; state.MarkChanged();
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"parameters":{"倍率":2},"dataSources":{"Rows":[{"金额":12.5}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var displayed = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>());
        Assert.Equal(25m, decimal.Parse(System.Net.WebUtility.HtmlDecode(displayed.Groups["value"].Value), NumberStyles.Number, CultureInfo.InvariantCulture));
    }
}

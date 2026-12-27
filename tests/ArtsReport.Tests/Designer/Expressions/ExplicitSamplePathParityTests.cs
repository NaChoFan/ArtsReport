using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>显式样例的存在性检查必须符合正式JSON路径读取；缺失检查刻意比正式空值回退严格。</summary>
public sealed class ExplicitSamplePathParityTests
{
    /// <summary>成功样例与完整Layout实际文本一致，且样例/预览不修改模板或复制业务数据到字段声明。</summary>
    [Theory]
    [InlineData("{\"Customer\":{\"Address\":{\"City\":\"示例市\"}}}", "示例市", "示例市")]
    [InlineData("{\"Customer\":{\"Address\":{\"City\":null}}}", "null（空值）", "")]
    [InlineData("{\"Customer\":null}", "null（空值）", "")]
    [InlineData("{\"Customer\":{\"Address\":null}}", "null（空值）", "")]
    [InlineData("{\"Customer\":{\"Address\":{\"City\":\"\"}}}", "\"\"（空字符串）", "")]
    [InlineData("{\"Customer\":{\"Address\":{\"City\":\"null\"}}}", "null", "null")]
    [InlineData("{\"Customer.Address.City\":\"flat\",\"Customer\":{\"Address\":{\"City\":\"nested\"}}}", "flat", "flat")]
    [InlineData("{\"Customer.Address.City\":null,\"Customer\":{\"Address\":{\"City\":\"nested\"}}}", "null（空值）", "")]
    [InlineData("{\"customer\":{\"ADDRESS\":{\"city\":\"ci\"}}}", "ci", "ci")]
    [InlineData("{\"Customer.Address.City\":null,\"Customer\":[1,2]}", "null（空值）", "")]
    public async Task ExplicitPresenceAndFormalPathReadAgree(string json, string sampleDisplay, string formalText)
    {
        var state = Create(); string before = await state.CaptureSavePointAsync();
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Fields.City]", json);
        Assert.True(sample.Succeeded, sample.Error); Assert.Equal(sampleDisplay, sample.DisplayValue);
        var context = await ReportPreviewData.Parse(state.Report, Payload(json)).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var text = Assert.IsType<TextLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        Assert.Equal(formalText, text.Text);
        Assert.True(await state.ApplyPreviewDataAsync(Payload(json))); Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
        Assert.Equal(before, await state.CaptureSavePointAsync()); Assert.Equal("不得执行SQL", state.Report.DataSources[0].Query);
        Assert.Equal("Customer.Address.City", state.Report.DataSources[0].Fields[0].Path);
    }

    /// <summary>缺失祖先/中间/叶节点不能冒充作者显式null；正式读取的历史缺失转null仍保持。</summary>
    [Theory]
    [InlineData("{}")][InlineData("{\"Customer\":{}}")][InlineData("{\"Customer\":{\"Address\":{}}}")]
    public async Task MissingSampleIsStricterThanFormalNullFallback(string json)
    {
        var state = Create(); var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Fields.City]", json);
        Assert.False(sample.Succeeded); Assert.Contains("样例缺少字段", sample.Error);
        var context = await ReportPreviewData.Parse(state.Report, Payload(json)).ResolveAsync(state.Report);
        var row = Assert.Single(Assert.Single(context.Tables, table => table.Name == "Rows").Rows); Assert.True(row.TryGet("City", out var value)); Assert.Null(value);
    }

    /// <summary>中间数组或标量不是空祖先，样例和正式绑定都拒绝，错误不得包含原值。</summary>
    [Theory]
    [InlineData("{\"Customer\":[\"SYNTHETIC_PRIVATE_VALUE\"]}")]
    [InlineData("{\"Customer\":\"SYNTHETIC_PRIVATE_VALUE\"}")]
    [InlineData("{\"Customer\":{\"Address\":[\"SYNTHETIC_PRIVATE_VALUE\"]}}")]
    public async Task InvalidIntermediateShapeIsNotMissingOrNull(string json)
    {
        var state = Create(); var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", "[Fields.City]", json);
        Assert.False(sample.Succeeded); Assert.Contains("中间节点不是JSON对象", sample.Error); Assert.DoesNotContain("SYNTHETIC_PRIVATE_VALUE", sample.Error);
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ReportPreviewData.Parse(state.Report, Payload(json)).ResolveAsync(state.Report));
        Assert.DoesNotContain("SYNTHETIC_PRIVATE_VALUE", error.Message);
    }

    private static string Payload(string json) => "{\"version\":1,\"dataSources\":{\"Rows\":[" + json + "]}}";

    private static DesignerState Create()
    {
        DesignerState state = new(); state.Report.DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行SQL",
            Fields = [new() { Name = "City", Path = "Customer.Address.City", DataType = "String" }] }];
        var page = state.Report.Pages[0]; page.Bands.Clear(); page.Bands.Add(new() { Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 20,
            Components = [new TextObject { Name = "CityText", Expression = "[Fields.City]", Width = 60, Height = 8 }] });
        return state;
    }
}

using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>保留基础算术的DBNull兼容类型，但消费时按空值比较/判断/展示，不能误成非空对象或空字符串。</summary>
public sealed class ArithmeticNullResultTests
{
    /// <summary>字段、参数和常量运算的直接返回类型保持既有DBNull契约，不引入默认参数类型转换。</summary>
    [Theory]
    [InlineData("[Fields.Amount] + 1")][InlineData("[Fields.Amount] * 0")]
    [InlineData("[Parameters.Offset] + 1")][InlineData("null + 1")]
    public void ArithmeticRawNullTypeRemainsCompatible(string expression)
    {
        Assert.Same(DBNull.Value, new BasicReportExpressionEvaluator().Evaluate(expression, Options()));
    }

    /// <summary>运算空值与null比较沿产品原比较器政策，不变成空字符串或任意非空对象。</summary>
    [Fact]
    public void ArithmeticNullCanBeComparedToNull()
        => Assert.Equal(true, new BasicReportExpressionEvaluator().Evaluate("[Fields.Amount] + 1 == null", Options()));

    /// <summary>显式null字段与默认null参数的运算显示明确空值标记，不返回成功但无文字的提示。</summary>
    [Theory]
    [InlineData("[Fields.Amount] + 1", "{\"Amount\":null}")]
    [InlineData("[Parameters.Offset] + 1", "{}")]
    public async Task OrdinarySampleShowsNullMarker(string expression, string json)
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", expression, json);
        Assert.True(result.Succeeded, result.Error); Assert.Equal("null（空值）", result.DisplayValue);
    }

    /// <summary>条件模式仍拒绝实际null值，不能将空结果转换成false后宣称条件试算成功。</summary>
    [Fact]
    public async Task NullArithmeticIsNotACondition()
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", "[Fields.Amount] + 1", "{\"Amount\":null}");
        Assert.False(result.Succeeded); Assert.Contains("布尔值", result.Error);
    }

    /// <summary>显式空/零的条件试算仍分别是实际true/false，不从显示文字猜布尔结果。</summary>
    [Theory]
    [InlineData("null", "true")][InlineData("0", "false")]
    public async Task NullAndZeroComparisonSamplesStayDistinct(string amount, string expected)
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", "[Fields.Amount] + 1 == null", "{\"Amount\":" + amount + "}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal(expected, result.DisplayValue, ignoreCase: true);
    }

    /// <summary>正式HTML条件也用相同空值比较，显式JSON的null和零不能混为同一高亮。</summary>
    [Theory]
    [InlineData("null", true)][InlineData("0", false)]
    public async Task CompletePreviewUsesSameNullSemantics(string amount, bool highlight)
    {
        DesignerState state = new(); state.Report.DataSources = Report().DataSources; var page = state.Report.Pages[0]; page.Bands.Clear();
        page.Bands.Add(new() { Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 20,
            Components = [new TextObject { Text = "合成记录", Width = 60, Height = 8,
                ConditionalFormats = [new() { Condition = "[Fields.Amount] + 1 == null", Background = "#ceb0c0" }] }] });
        Assert.True(await state.ApplyPreviewDataAsync("{\"version\":1,\"dataSources\":{\"Rows\":[{\"Amount\":" + amount + "}]}}"));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        Assert.Equal(highlight, html.Contains("#ceb0c0", StringComparison.Ordinal));
    }

    /// <summary>零、普通字符串和空字符串不是null，非空运算仍保留真实值。</summary>
    [Fact]
    public void NonNullResultsKeepTheirTypesAndValues()
    {
        var options = Options(); options.ExecutionContext.CurrentRow = new(new Dictionary<string, object?> { ["Amount"] = 0m, ["Message"] = "" });
        BasicReportExpressionEvaluator evaluator = new();
        Assert.Equal(1m, Convert.ToDecimal(evaluator.Evaluate("[Fields.Amount] + 1", options)));
        Assert.Equal("X", evaluator.Evaluate("[Fields.Message] + 'X'", options));
        Assert.Equal("", evaluator.Evaluate("[Fields.Message]", options));
    }

    /// <summary>未知算术仍是原明确异常，不通过空值规范化吞掉求值错误。</summary>
    [Fact]
    public void UnknownArithmeticStillThrows()
        => Assert.Throws<ReportExpressionException>(() => new BasicReportExpressionEvaluator().Evaluate("UnknownIdentifier + 1", Options()));

    /// <summary>原始算术结果交给字段后，IsNull也按空值判断；非空文字和空字符串仍不是null。</summary>
    [Fact]
    public void IsNullRecognizesRawArithmeticNullWithoutChangingItsType()
    {
        var options = Options(); BasicReportExpressionEvaluator evaluator = new();
        object? raw = evaluator.Evaluate("[Fields.Amount] + 1", options); Assert.Same(DBNull.Value, raw);
        options.ExecutionContext.CurrentRow = new(new Dictionary<string, object?> { ["Result"] = raw, ["Empty"] = "", ["Text"] = "null" });
        Assert.Equal(true, evaluator.Evaluate("IsNull([Fields.Result])", options));
        Assert.Same(DBNull.Value, evaluator.Evaluate("[Fields.Result] + 1", options));
        Assert.Equal(false, evaluator.Evaluate("IsNull([Fields.Empty])", options));
        Assert.Equal(false, evaluator.Evaluate("IsNull([Fields.Text])", options));
    }

    private static ExpressionEvaluationOptions Options() => new() { ExecutionContext = new() { CurrentRow = new(new Dictionary<string, object?> { ["Amount"] = null }) } };
    private static ReportDocument Report() => new() { DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [new() { Name = "Amount", DataType = "Decimal" }] }],
        Parameters = [new() { Name = "Offset", DataType = "Decimal", DefaultValue = null }] };
}

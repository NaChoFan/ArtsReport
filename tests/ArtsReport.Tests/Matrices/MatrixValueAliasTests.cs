using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>Value短名必须在真实矩阵聚合帧中使用数值，而不是把未知文字与阈值比较后碰巧命中样式。</summary>
public sealed class MatrixValueAliasTests
{
    private static object? Evaluate(string expression, double? value) => new BasicReportExpressionEvaluator().Evaluate(expression,
        new() { ExecutionContext = new() { CurrentMatrixCell = new() { Name = "Matrix1", AggregateValue = value } } });

    /// <summary>多阈值、相等、算术、方括号和空值都要使用实际聚合；大小写忽略，字符串字面量不替换。</summary>
    [Theory]
    [InlineData("Value > 1", 3d, true)][InlineData("Value > 100", 3d, false)]
    [InlineData("Value == 3", 3d, true)][InlineData("value < 1", 3d, false)]
    [InlineData("Value + 1 == 4", 3d, true)][InlineData("[Value] + 1 == 4", 3d, true)]
    [InlineData("IsNull(Value)", null, true)][InlineData("Value == null", null, true)]
    public void ActualAggregateDrivesCondition(string expression, double? aggregate, bool expected)
        => Assert.Equal(expected, Assert.IsType<bool>(Evaluate(expression, aggregate)));

    /// <summary>正式完整预览在聚合3+4=7后，阈值5命中、阈值10不命中；不能只保留命中例掩盖字符串比较。</summary>
    [Theory]
    [InlineData(5, true)][InlineData(10, false)]
    public async Task FullPreviewUsesActualThreshold(int threshold, bool expected)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行" });
        MatrixObject matrix = new() { Name = "Matrix1", DataSourceName = "Rows", Width = 80, Height = 20,
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]",
            Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = [new() { Condition = $"Value > {threshold}", Background = "#aabbcc" }] } } } };
        page.Bands.Add(new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":3},{"R":"A","C":"B","V":4}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        Assert.Equal(expected, html.Contains("#aabbcc", StringComparison.Ordinal));
    }

    /// <summary>字段、参数、限定名和字面量不被别名替换吃掉；普通上下文仍沿旧解析，不自动获得聚合。</summary>
    [Fact]
    public void AliasDoesNotStealFieldsParametersOrLiterals()
    {
        ReportExecutionContext context = new() { CurrentRow = new(new Dictionary<string, object?> { ["Value"] = 99m }),
            CurrentMatrixCell = new() { Name = "Matrix1", AggregateValue = 3 } };
        context.Parameters.Set("Value", 4m); BasicReportExpressionEvaluator evaluator = new();
        ExpressionEvaluationOptions options = new() { ExecutionContext = context };
        foreach (string expression in new[] { "Value == 3", "[Fields.Value] == 99", "[Fields.Value] + 1 == 100", "[Parameters.Value] == 4", "Matrix1.AggregateValue == 3", "\"Value\" == \"Value\"" })
            Assert.Equal(true, evaluator.Evaluate(expression, options));
        Assert.Equal(false, evaluator.Evaluate("Value == 99", options));
        context.CurrentMatrixCell = null;
        Assert.Equal("Value", evaluator.Evaluate("Value", options));
        Assert.Equal(100m, Convert.ToDecimal(evaluator.Evaluate("[Value] + 1", options)));
        Assert.Equal(99m, context.GetCurrentFieldValue("Value")); Assert.Equal(4m, context.Parameters.Get("Value"));
    }

    /// <summary>专用手工帧与正式Value聚合相同；方括号算术/空值/参数.Value均不借普通行试算。</summary>
    [Theory]
    [InlineData("Value > 1", 3d, true)][InlineData("Value > 100", 3d, false)]
    [InlineData("[Value] + 1 == 4", 3d, true)][InlineData("IsNull(Value)", null, true)]
    [InlineData("Value > [Parameters.Value]", 3d, false)][InlineData("\"Value\" == \"Value\"", 3d, true)]
    public async Task DedicatedSampleUsesAliasOnlyInMatrixMode(string expression, double? aggregate, bool expected)
    {
        ReportDocument report = new() { Parameters = [new() { Name = "Value", DataType = "Decimal", DefaultValue = "99" }] };
        string json = System.Text.Json.JsonSerializer.Serialize(new { AggregateValue = aggregate, RowIndex = 0, ColumnIndex = 0 });
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(report, "Matrix1", expression, json);
        Assert.True(result.Succeeded, result.Error); Assert.Equal(expected.ToString(), result.DisplayValue, ignoreCase: true);
        Assert.False((await DesignerExpressionSample.EvaluateConditionAsync(report, null, "Value > 1", "{}")).Succeeded);
    }
}

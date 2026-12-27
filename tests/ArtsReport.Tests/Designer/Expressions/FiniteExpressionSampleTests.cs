using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>安全试算不能把实际计算的无穷大/NaN当作已验证数值；不改正式默认运算兼容。</summary>
public sealed class FiniteExpressionSampleTests
{
    /// <summary>除零的正/负无穷和NaN不能作为成功的数值试算。</summary>
    [Theory]
    [InlineData("1 / 0")][InlineData("-1 / 0")][InlineData("0 / 0")]
    public async Task NonFiniteArithmeticResultIsNotSuccess(string expression)
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", expression, "{}");
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue); Assert.NotNull(result.Error);
    }

    /// <summary>中间非有限值也不能隐藏在最终bool中而得到“条件试算成功”。</summary>
    [Theory]
    [InlineData("1 / 0 > 0")][InlineData("0 / 0 == 0")]
    public async Task NonFiniteIntermediateCannotHideInBoolean(string expression)
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", expression, "{}");
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue); Assert.NotNull(result.Error);
    }

    /// <summary>输入本身有限仍可能乘法溢出，不能只验证JSON原值。</summary>
    [Fact]
    public async Task FiniteInputCanOverflowDuringArithmetic()
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", "[Fields.Amount] * 10", "{\"Amount\":1e308}");
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue);
    }

    /// <summary>历史未知类型推断可能产生非有限double，直接字段的最终结果也必须核对。</summary>
    [Fact]
    public async Task InferredNonFiniteFieldIsNotSuccess()
    {
        var report = Report(); report.DataSources[0].Fields[0].DataType = "Object";
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", "[Fields.Amount]", "{\"Amount\":1e400}");
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue);
    }

    /// <summary>文字NaN或Infinity不是数值，不据显示字符串误杀合法提示。</summary>
    [Theory]
    [InlineData("NaN")][InlineData("Infinity")][InlineData("-Infinity")]
    public async Task NonFiniteLookingTextRemainsText(string text)
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", "\"" + text + "\"", "{}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal(text, result.DisplayValue);
    }

    /// <summary>普通有限除法包含零结果仍可试算，不将零当失败。</summary>
    [Theory]
    [InlineData("4 / 2", "2")][InlineData("0 / 1", "0")]
    public async Task FiniteDivisionRemainsValid(string expression, string expected)
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", expression, "{}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal(expected, result.DisplayValue);
    }

    /// <summary>空哨兵不属于非有限浮点，仍明确展示空值。</summary>
    [Fact]
    public async Task NullArithmeticRetainsNullMarker()
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", "[Fields.Amount] + 1", "{\"Amount\":null}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("null（空值）", result.DisplayValue);
    }

    /// <summary>短路未执行的分支不制造数值错误，验证不能静态扫描除号来猜失败。</summary>
    [Theory]
    [InlineData("false && 1 / 0 > 0", "false")][InlineData("true || 1 / 0 > 0", "true")]
    public async Task UnevaluatedBranchDoesNotFailSample(string expression, string expected)
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", expression, "{}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal(expected, result.DisplayValue, ignoreCase: true);
    }

    /// <summary>专用Matrix样例复用同一安全核心，不能因有合法聚合帧就放行中间无穷。</summary>
    [Fact]
    public async Task MatrixConditionUsesSameFiniteArithmeticPolicy()
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(new(), "Matrix1", "1 / 0 > 0", """{"AggregateValue":3,"RowIndex":0,"ColumnIndex":0}""");
        Assert.False(result.Succeeded); Assert.NotNull(result.Error);
    }

    /// <summary>正式默认值仍按System.Data返回无穷；只有显式严格模式拒绝，且在比较递归中保持该选项。</summary>
    [Fact]
    public void StrictBasicArithmeticIsOptInAndPropagatesToComparison()
    {
        BasicReportExpressionEvaluator evaluator = new(); ExpressionEvaluationOptions compatible = new();
        Assert.False(compatible.RequireFiniteBasicArithmetic);
        double raw = Assert.IsType<double>(evaluator.Evaluate("1 / 0", compatible)); Assert.True(double.IsPositiveInfinity(raw));
        // 旧比较器的非数值回退按当前区域文字比较，不能替它假设“无穷必然大于零”的新数值语义。
        bool legacyComparison = StringComparer.CurrentCultureIgnoreCase.Compare(Convert.ToString(raw), Convert.ToString(0m)) > 0;
        Assert.Equal(legacyComparison, evaluator.Evaluate("1 / 0 > 0", compatible));
        ExpressionEvaluationOptions strict = new() { RequireFiniteBasicArithmetic = true };
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("1 / 0", strict));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("1 / 0 > 0", strict));
        Assert.Equal(evaluator.Evaluate("4 / 2", compatible), evaluator.Evaluate("4 / 2", strict));
    }

    private static ReportDocument Report() => new() { DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [new() { Name = "Amount", DataType = "Double" }] }] };
}

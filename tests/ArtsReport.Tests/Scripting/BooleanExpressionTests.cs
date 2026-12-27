using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>基础布尔条件的优先级、短路和引号边界，防止Matrix复杂过滤被误当作单个比较。</summary>
public sealed class BooleanExpressionTests
{
    /// <summary>括号、取反和逻辑运算遵循C#顺序，短路分支不执行未知函数。</summary>
    [Theory]
    [InlineData("true", true)] [InlineData("false", false)]
    [InlineData("true || Missing()", true)] [InlineData("false && Missing()", false)]
    [InlineData("false || true && false", false)]
    [InlineData("(false || true) && true", true)]
    [InlineData("!((true && false) || false)", true)]
    [InlineData("'a&&b' == 'a&&b'", true)]
    [InlineData("\"a||b\" == \"a||b\"", true)]
    public void BooleanCombinationsEvaluateCorrectly(string expression, bool expected)
        => Assert.Equal(expected, new BasicReportExpressionEvaluator().Evaluate(expression, new()));

    /// <summary>非布尔操作数不能被自动当作true，实际执行的未知函数也不能被短路掩盖。</summary>
    [Theory]
    [InlineData("true && 1")] [InlineData("false || Missing()")]
    public void InvalidExecutedOperandFails(string expression)
        => Assert.Throws<ReportExpressionException>(() => new BasicReportExpressionEvaluator().Evaluate(expression, new()));
}

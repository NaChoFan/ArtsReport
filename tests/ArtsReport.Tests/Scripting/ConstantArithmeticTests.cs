using System.Data;
using ArtsReport.Core;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>约束空表常量计算的既有数值/字符串语义，不能因AOT优化而改用不兼容的简化语法。</summary>
public sealed class ConstantArithmeticTests
{
    /// <summary>类型与值都和System.Data常量表达式保持一致，包括整数、decimal、指数和字符串拼接。</summary>
    [Theory]
    [InlineData("1+2*3")]
    [InlineData("(1+2)*3")]
    [InlineData("-2+5")]
    [InlineData("2147483648+2")]
    [InlineData("1.5*2")]
    [InlineData("1e2+3")]
    [InlineData("5/2")]
    [InlineData("5%2")]
    [InlineData("'中''文'+'报表'")]
    [InlineData("NULL+1")]
    [InlineData("IsNull(NULL,2)+1")]
    [InlineData("IIF(True,2,3)+1")]
    [InlineData("Convert('2','System.Int32')+1")]
    [InlineData("Convert('2.5','System.Decimal')+1")]
    [InlineData("Len('a+b')+1")]
    [InlineData("Substring('a+b',2,2)+'x'")]
    [InlineData("Trim(' a+b ')+'x'")]
    public void ConstantValuesAndTypesRemainCompatible(string expression)
    {
        using DataTable reference = new();
        object expected = reference.Compute(expression, string.Empty);
        object? actual = new BasicReportExpressionEvaluator().Evaluate(expression, new());
        Assert.Equal(expected.GetType(), actual!.GetType());
        Assert.Equal(expected, actual);
    }

    /// <summary>字段只以转义后字面量进入常量计算；值中的运算符不能变成新的表达式。</summary>
    [Fact]
    public void FieldValuesDoNotBecomeExecutableTokens()
    {
        ExpressionEvaluationOptions options = new() { ExecutionContext = new() { CurrentRow = new ReportDataRow(new Dictionary<string, object?> { ["Text"] = "a'+42+'b" }) } };
        Assert.Equal("a'+42+'bx", new BasicReportExpressionEvaluator().Evaluate("[Fields.Text]+'x'", options));
    }

    /// <summary>计算表没有注册业务列，因此未知列访问必须失败，不能利用AOT标注静默返回原文本。</summary>
    [Fact]
    public void UnboundDataColumnRemainsRejected()
        => Assert.Throws<ReportExpressionException>(() => new BasicReportExpressionEvaluator().Evaluate("MissingColumn+1", new()));
}

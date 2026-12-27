using ArtsReport.Scripting;

namespace ArtsReport.Tests.Text;

/// <summary>基础求值器对纯C#文本字面量与参数/操作数复用唯一解析，转义及字段状正文不泄露引号。</summary>
public sealed class BasicTextLiteralTests
{
    /// <summary>普通/逐字/原始字符串及单字符由Roslyn解码，不执行其中的报表字段。</summary>
    [Theory]
    [InlineData("\"[Orders.Name]\"", "[Orders.Name]")]
    [InlineData("[\"[Orders.Name]\"]", "[Orders.Name]")]
    [InlineData("\"a\\\"b\"", "a\"b")]
    [InlineData("\"a\\nb\"", "a\nb")]
    [InlineData("@\"a\"\"b\"", "a\"b")]
    [InlineData("\"\"\"[Orders.Name]\"\"\"", "[Orders.Name]")]
    [InlineData("'A'", 'A')]
    public void StandaloneLiteralHasActualValue(string expression, object expected)
        => Assert.Equal(expected, new BasicReportExpressionEvaluator().Evaluate(expression, new()));

    /// <summary>已有函数参数也采用同一转义规则，不再另行删除首尾引号。</summary>
    [Fact]
    public void FunctionArgumentUsesSameTextLiteralDecoder()
        => Assert.Equal("a\"b", new BasicReportExpressionEvaluator().Evaluate("Lower(\"A\\\"B\")", new()));
}

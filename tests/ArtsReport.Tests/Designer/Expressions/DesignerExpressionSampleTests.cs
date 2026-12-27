using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>单条脱敏样例只走正式JSON类型读取与基础求值，不接触外部数据或模板脚本。</summary>
public sealed class DesignerExpressionSampleTests
{
    private static ReportDocument Report()
    {
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Source = "不得访问的连接",
            Query = "不得执行的SQL", Fields = [new() { Name = "Amount", DataType = "Decimal" },
                new() { Name = "Name" }, new() { Name = "City", Path = "Customer.City" },
                new() { Name = "Total", Expression = "[Fields.Amount]*2" }] });
        report.Parameters.Add(new() { Name = "Title", DefaultValue = "样例标题" });
        return report;
    }

    /// <summary>使用与正式JSON源相同的严格Decimal读取和大小写匹配，不改SQL定义。</summary>
    [Fact]
    public async Task ComputesDecimalWithoutReadingSqlOrMutatingSource()
    {
        var report = Report();
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", "[Fields.Amount]*2", "{\"Amount\":12.5}");
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(25m, decimal.Parse(result.DisplayValue!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(ReportDataSourceKind.Sql, report.DataSources[0].Kind);
        Assert.Equal("不得执行的SQL", report.DataSources[0].Query);
    }

    /// <summary>明确区分null、空字符串和样例缺字段；坏类型不回退默认值。</summary>
    [Theory]
    [InlineData("[Fields.Name]", "{\"Name\":null}", true, "null（空值）")]
    [InlineData("[Fields.Name]", "{\"Name\":\"\"}", true, "\"\"（空字符串）")]
    [InlineData("[Fields.Name]", "{}", false, null)]
    [InlineData("[Fields.Amount]", "{\"Amount\":\"不是数字\"}", false, null)]
    [InlineData("[Fields.Name]", "{\"Name\":1,\"name\":2}", false, null)]
    [InlineData("[Fields.City]", "{\"Customer\":{}}", false, null)]
    [InlineData("[Fields.City]", "{\"Customer\":null}", true, "null（空值）")]
    [InlineData("[Fields.City]", "{\"Customer.City\":\"示例市\"}", true, "示例市")]
    public async Task DistinguishesEmptyMissingAndInvalid(string expression, string sample, bool success, string? display)
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", expression, sample);
        Assert.Equal(success, result.Succeeded);
        if (success) Assert.Equal(display, result.DisplayValue);
        else Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    /// <summary>嵌套路径与参数默认值复用产品语义，函数只调用基础求值器。</summary>
    [Theory]
    [InlineData("Upper([Fields.City])", "{\"Customer\":{\"City\":\"abc\"}}", "ABC")]
    [InlineData("[Parameters.Title]", "{}", "样例标题")]
    [InlineData("Len(\"[Fields.NotAReference]\")", "{}", "22")]
    public async Task SupportsExplicitPathsParametersAndLiterals(string expression, string sample, string expected)
    {
        var result = await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", expression, sample);
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(expected, result.DisplayValue);
    }

    /// <summary>用实际候选片段试算分组和小数位，并检查可省略的精度不触发参数校验。</summary>
    [Fact]
    public async Task FormatNumberSnippetSupportsOptionalPrecision()
    {
        var report = Report();
        var snippet = Assert.Single(DesignerExpressionCatalog.Build(report, "Rows"), item => item.Name == "FormatNumber").Snippet;
        const string sample = "{\"Amount\":1234.5}";
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", snippet, sample);
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(1234.5m.ToString("N2", System.Globalization.CultureInfo.CurrentCulture), result.DisplayValue);
        var single = await DesignerExpressionSample.EvaluateAsync(report, "Rows", "FormatNumber([Fields.Amount])", sample);
        Assert.True(single.Succeeded, single.Error);
    }

    /// <summary>不把未知代码原样返回、关系未验证或动态计算字段冒称成功。</summary>
    [Theory]
    [InlineData("System.IO.File.ReadAllText(\"secret\")")]
    [InlineData("UnknownFunction(1)")]
    [InlineData("Sum([Fields.Amount])")]
    [InlineData("[Page]")]
    [InlineData("[Fields.Total]")]
    [InlineData("[Fields.Parent.Title]")]
    [InlineData("[Fields.Absent]")]
    [InlineData("$\"interpolated\"")]
    [InlineData("Upper(\"a\",\"b\")")]
    [InlineData("Upper()")]
    [InlineData("FormatNumber()")]
    [InlineData("FormatNumber(1, 2, 3)")]
    [InlineData("FormatNumber((1, 2))")]
    [InlineData("(1, 2)")]
    [InlineData("1 2")]
    [InlineData("1..2")]
    public async Task UnsupportedEvaluationIsExplicit(string expression) =>
        Assert.False((await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", expression, "{\"Amount\":2,\"Total\":999}")).Succeeded);

    /// <summary>文件路径/数组/过深表达式以及超限输入不能进入试算。</summary>
    [Theory]
    [InlineData("C:\\private.json")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task RejectsNonObjectSamples(string sample) =>
        Assert.False((await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", "1+2", sample)).Succeeded);

    /// <summary>长度与递归深度有界；预取消明确传播，不被中文错误结果吞掉。</summary>
    [Fact]
    public async Task EnforcesLimitsAndCancellation()
    {
        Assert.False((await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", new string('1', 2049), "{}")).Succeeded);
        Assert.False((await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", "1", new string(' ', 32769))).Succeeded);
        Assert.False((await DesignerExpressionSample.EvaluateAsync(Report(), "Rows", new string('(', 33) + "1" + new string(')', 33), "{}")).Succeeded);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DesignerExpressionSample.EvaluateAsync(Report(), "Rows", "1", "{}", new(true)));
    }
}

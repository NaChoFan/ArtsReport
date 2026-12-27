using System.Data;
using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>验证 FastReport 数字表达式从原始模板到准备页的行为，使用合成数据，不访问设备。</summary>
public sealed class FormatNumberTests
{
    /// <summary>同一 FRX 直接读取或保存重开后，字段、四则与负小数字面量都应逐行产生最终文字。</summary>
    /// <param name="roundTrip">是否先保存为 FRX 再加载。</param>
    /// <param name="useScript">是否显式启用受信任的 Roslyn 表达式会话。</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PrepareFrxUsesEachRegisteredRow(bool roundTrip, bool useScript)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            using Report report = new();
            await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "format-number.frx"));
            if (roundTrip)
            {
                using MemoryStream saved = new();
                await report.SaveAsync(saved, "test.frx");
                saved.Position = 0;
                await report.LoadAsync(saved, "test.frx");
            }

            report.AllowScriptExecution = useScript;
            DataTable table = new("明细");
            table.Columns.Add("金额", typeof(decimal));
            table.Rows.Add(1234.56m);
            table.Rows.Add(-2m);
            report.RegisterData(table, "明细");
            var page = Assert.Single((await report.PrepareAsync()).Pages);
            var texts = page.Bands.SelectMany(band => band.Components).Select(component => Assert.IsType<TextLayoutContent>(component.Content));
            Assert.Equal(new[] { "1,234.56", "合计 2,469 / -1,234.6", "-2.00", "合计 -4 / -1,234.6" }, texts.Select(text => text.Text));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>直接使用原版表名字段路径和当前行，默认位数与分隔符来自区域，显式精度不能修改宿主设置。</summary>
    [Fact]
    public void QualifiedFieldRespectsCultureAndOriginalDecimal()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo culture = new("de-DE", false);
            culture.NumberFormat.NumberDecimalDigits = 4;
            CultureInfo.CurrentCulture = culture;
            ReportDataRow row = new(new Dictionary<string, object?> { ["字段"] = -9007199254740993.567m });
            ExpressionEvaluationOptions options = new() { ExecutionContext = new() { CurrentRow = row, CurrentDataSourceName = "表" } };
            options.ExecutionContext.SetTable(new("表", [new(), row]));
            BasicReportExpressionEvaluator evaluator = new();
            Assert.Equal("-9.007.199.254.740.993,57", evaluator.Evaluate("[FormatNumber([表.字段], 2)]", options));
            Assert.Equal("-9.007.199.254.740.993,5670", evaluator.Evaluate("formatnumber([表.字段])", options));
            Assert.Equal("-9.007.199.254.740.994", evaluator.Evaluate("FormatNumber([表.字段], 0)", options));
            Assert.Equal(4, culture.NumberFormat.NumberDecimalDigits);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>旧版的数字函数不尝试把文本解析成金额，空值和零也有不同的显示。</summary>
    [Fact]
    public void StringsAndDatabaseNullAreNotCoercedToNumbers()
    {
        BasicReportExpressionEvaluator evaluator = new();
        ReportDataRow row = new();
        ExpressionEvaluationOptions options = new() { ExecutionContext = new() { CurrentRow = row } };
        foreach (object? value in new object?[] { "001234.5", "金额异常", "", null, DBNull.Value })
        {
            row.Set("值", value);
            Assert.Equal(value as string ?? "", evaluator.Evaluate("FormatNumber([Fields.值], 2)", options));
        }
        Assert.Equal("", evaluator.Evaluate("FormatNumber(null)", options));
        Assert.Equal("", evaluator.Evaluate("FormatNumber([Fields.值] + 1, 2)", options));
        Assert.Equal("0", evaluator.Evaluate("FormatNumber(0, 0)", options));
        Assert.Equal("1,234.5", evaluator.Evaluate("FormatNumber(\"1,234.5\", 0)", options));
        Assert.Equal("a\",b", evaluator.Evaluate("FormatNumber(\"a\\\",b\", 0)", options));
    }

    /// <summary>聚合条件内部的逗号不拆参数，嵌套外层函数、动态精度和算术共用当前上下文。</summary>
    [Fact]
    public void NestedCallsKeepTheirArgumentsAndRowScope()
    {
        BasicReportExpressionEvaluator evaluator = new();
        ReportDataRow first = new(new Dictionary<string, object?> { ["N"] = 1234.56m });
        ReportDataRow second = new(new Dictionary<string, object?> { ["N"] = -20m });
        ExpressionEvaluationOptions options = new() { ExecutionContext = new() { CurrentRow = second, CurrentGroupRows = [first, second] } };
        options.ExecutionContext.Parameters.Set("Digits", 1);
        string expected = 1234.56m.ToString("N2", CultureInfo.CurrentCulture);
        Assert.Equal(expected, evaluator.Evaluate("FormatNumber(Sum([Fields.N], [Fields.N] > 0), [Parameters.Digits] + 1)", options));
        Assert.Equal(2469.12m.ToString("N2", CultureInfo.CurrentCulture),
            evaluator.Evaluate("FormatNumber(Sum([Fields.N] * 2, [Fields.N] > 0), 2)", options));
        Assert.Same(second, options.ExecutionContext.CurrentRow);
        Assert.Equal(expected.Length, evaluator.Evaluate("Len(FormatNumber(1234.56, 1 + 1))", options));
        Assert.Equal((-20m).ToString("N1", CultureInfo.CurrentCulture), evaluator.Evaluate("FormatNumber([Fields.N], [Parameters.Digits])", options));
        Assert.Equal("ABC", evaluator.Evaluate("Upper(FormatNumber(\"abc\", 2))", options));
    }

    /// <summary>分组括号不代表负号，浮点常量和十进制常量在舍入中点遵循各自的 .NET 数字类型。</summary>
    [Fact]
    public void ParenthesesAndLiteralTypesArePreserved()
    {
        BasicReportExpressionEvaluator evaluator = new();
        Assert.Equal(1234m.ToString("N2", CultureInfo.CurrentCulture), evaluator.Evaluate("FormatNumber((1234), (2))", new()));
        Assert.Equal(1.125d.ToString("N2", CultureInfo.CurrentCulture), evaluator.Evaluate("FormatNumber(1.125, 2)", new()));
        Assert.Equal((-1.125m).ToString("N2", CultureInfo.CurrentCulture), evaluator.Evaluate("FormatNumber(-1.125m, 2)", new()));
    }

    /// <summary>最高合法精度应可用，更大的位数在进入 .NET 格式化前即被拒绝。</summary>
    [Fact]
    public void MaximumPrecisionIsSupported()
        => Assert.Equal(1m.ToString("N99", CultureInfo.CurrentCulture), new BasicReportExpressionEvaluator().Evaluate("FormatNumber(1, 99)", new()));

    /// <summary>无效的参数个数和精度一律明确报错，不能自动舍入、截断或回退到默认位数。</summary>
    /// <param name="arguments">故意构造的错误参数列表。</param>
    [Theory]
    [InlineData("")]
    [InlineData(", 2")]
    [InlineData("1,")]
    [InlineData("1, 2, 3")]
    [InlineData("1, -1")]
    [InlineData("1, 100")]
    [InlineData("1, 2147483647")]
    [InlineData("1, 9999999999999999999999")]
    [InlineData("1, 1.5")]
    [InlineData("1, \"2\"")]
    [InlineData("1, null")]
    [InlineData("1, true")]
    [InlineData("null, 99 + 1")]
    public void InvalidArgumentsHaveFunctionDiagnostic(string arguments)
    {
        var error = Assert.Throws<ReportExpressionException>(() => new BasicReportExpressionEvaluator().Evaluate($"FormatNumber({arguments})", new()));
        Assert.Contains("FormatNumber", error.Message);
    }

    /// <summary>未知函数仍按函数名报错，严格试算不能把非有限数值转成文字绕过校验。</summary>
    [Fact]
    public void DiagnosticAndFiniteArithmeticPolicyArePreserved()
    {
        BasicReportExpressionEvaluator evaluator = new();
        var error = Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("FormatNumber(Missing(1), 2)", new()));
        Assert.Equal("暂不支持表达式函数 Missing。", error.Message);
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("FormatNumber(1, 2", new()));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("FormatNumber(1, 2)extra", new()));
        ExpressionEvaluationOptions options = new() { RequireFiniteBasicArithmetic = true };
        options.ExecutionContext.CurrentRow = new(new Dictionary<string, object?> { ["N"] = double.NaN });
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("FormatNumber([Fields.N], 2)", options));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("FormatNumber(1 / 0, 2)", options));
        Assert.Equal("NaN", evaluator.Evaluate("FormatNumber(\"NaN\", 2)", options));
        Assert.Equal(true, evaluator.Evaluate("true || FormatNumber(1, 100) == \"0\"", options));
    }
}

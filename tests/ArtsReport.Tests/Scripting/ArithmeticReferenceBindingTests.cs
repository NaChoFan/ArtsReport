using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>算术引用必须按字段/参数/矩阵上下文解释，不能丢参数或篡改输入字面量。</summary>
public sealed class ArithmeticReferenceBindingTests
{
    private static ExpressionEvaluationOptions Options()
    {
        ReportExecutionContext context = new()
        {
            CurrentRow = new(new Dictionary<string, object?> { ["Amount"] = 3m, ["Value"] = 99m, ["Parameters.Offset"] = 999m }),
            CurrentMatrixCell = new() { Name = "Matrix1", AggregateValue = 7, RowIndex = 0, ColumnIndex = 1 },
        };
        context.Parameters.Set("Offset", 4m); context.Parameters.Set("Group.Offset", 2m); return new() { ExecutionContext = context };
    }

    /// <summary>显式参数、混合字段、带括号矩阵成员及普通短字段各用正确来源。</summary>
    [Theory]
    [InlineData("[Parameters.Offset] + 1", 5)]
    [InlineData("[Fields.Amount] + [Parameters.Offset]", 7)]
    [InlineData("[Matrix1.AggregateValue] + 1", 8)]
    [InlineData("[Matrix1.RowIndex] + 2", 2)]
    [InlineData("[Amount] + 1", 4)]
    [InlineData("[Fields.Parameters.Offset] + 1", 1000)]
    [InlineData("[Parameters.Group.Offset] + 1", 3)]
    public void NumericReferencesUseTheirOwnNamespace(string expression, int expected)
    {
        object? result = new BasicReportExpressionEvaluator().Evaluate(expression, Options());
        Assert.NotNull(result); Assert.Equal(expected, Convert.ToDecimal(result));
    }

    /// <summary>算术中包含引用形状的输入字面量保持原文字，不参与字段或Value占位。</summary>
    [Theory]
    [InlineData("'[Fields.Amount]' + 'X'", "[Fields.Amount]X")]
    [InlineData("'[Fields.Value]' + '!'", "[Fields.Value]!")]
    public void LiteralReferenceTextIsNotResolved(string expression, string expected)
        => Assert.Equal(expected, new BasicReportExpressionEvaluator().Evaluate(expression, Options()));

    /// <summary>字段/参数值中即使含引用形状和矩阵短名，也只能作为安全常量，不再次解析。</summary>
    [Fact]
    public void InsertedValuesAreNotReinterpreted()
    {
        var options = Options(); const string text = "[Fields.Amount] / Value / Matrix1.RowIndex";
        options.ExecutionContext.CurrentRow = new(new Dictionary<string, object?> { ["Message"] = text });
        options.ExecutionContext.Parameters.Set("Message", text);
        BasicReportExpressionEvaluator evaluator = new();
        Assert.Equal(text + "X", evaluator.Evaluate("[Fields.Message] + 'X'", options));
        Assert.Equal(text + "X", evaluator.Evaluate("[Parameters.Message] + 'X'", options));
    }

    /// <summary>实际关系字段沿原统一读取入口每个出现只解析一次，不因命名空间分派多读业务行。</summary>
    [Fact]
    public void RelatedFieldIsResolvedOncePerOccurrence()
    {
        var options = Options(); int reads = 0; options.ExecutionContext.CurrentDataSourceName = "Rows";
        options.ExecutionContext.ResolveRelatedFieldValue = (_, _, path) => { Assert.Equal("Parent.Amount", path); reads++; return 4m; };
        Assert.Equal(5m, Convert.ToDecimal(new BasicReportExpressionEvaluator().Evaluate("[Fields.Parent.Amount] + 1", options)));
        Assert.Equal(1, reads);
    }

    /// <summary>矩阵括号变量与裸变量的错名称策略一致，不回退到不存在的普通行键而静默产空。</summary>
    [Fact]
    public void ForeignMatrixBracketMemberIsNotAFieldFallback()
        => Assert.Throws<ReportExpressionException>(() => new BasicReportExpressionEvaluator().Evaluate("[Other.RowIndex] + 1", Options()));

    /// <summary>普通样例绑定真实的字符串默认参数并拼接，不静默得到DBNull；数值默认值类型解析是独立待办。</summary>
    [Fact]
    public async Task OrdinarySampleIncludesDeclaredStringParameter()
    {
        ReportDocument report = new() { DataSources = [new() { Name = "Rows", Fields = [new() { Name = "Amount", DataType = "Decimal" }] }],
            Parameters = [new() { Name = "Offset", DataType = "String", DefaultValue = "4" }] };
        var result = await DesignerExpressionSample.EvaluateAsync(report, "Rows", "[Fields.Amount] + [Parameters.Offset]", "{\"Amount\":3}");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("34", result.DisplayValue);
    }

    /// <summary>矩阵手工帧的限定成员加法必须参与布尔比较，与无括号形式同义。</summary>
    [Fact]
    public async Task MatrixSampleBracketedMemberArithmeticIsReal()
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(new(), "Matrix1", "[Matrix1.AggregateValue] + 1 > 7",
            """{"AggregateValue":7,"RowIndex":0,"ColumnIndex":0}""");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("true", result.DisplayValue, ignoreCase: true);
    }

    /// <summary>正式两阈值预览显式提供类型化数值参数，不借尚未实现的默认值类型解析证明算术正确。</summary>
    [Theory]
    [InlineData(5, true)][InlineData(10, false)]
    public async Task FullMatrixPreviewIncludesParameterArithmetic(int threshold, bool expected)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行" });
        state.Report.Parameters.Add(new() { Name = "Threshold", DataType = "Decimal", DefaultValue = threshold.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        MatrixObject matrix = new() { Name = "Matrix1", DataSourceName = "Rows", Width = 80, Height = 20,
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]",
            Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = [new() { Condition = "Value > [Parameters.Threshold] + 1", Background = "#bbaacc" }] } } } };
        page.Bands.Add(new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        string payload = "{\"version\":1,\"parameters\":{\"Threshold\":" + threshold.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "},\"dataSources\":{\"Rows\":[{\"R\":\"A\",\"C\":\"B\",\"V\":7}]}}";
        Assert.True(await state.ApplyPreviewDataAsync(payload));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        Assert.Equal(expected, html.Contains("#bbaacc", StringComparison.Ordinal));
    }
}

using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Matrices;

/// <summary>矩阵条件样例只消费显式聚合帧，不借宿主或Own行；后台安全契约不代表角色编辑器或GUI已接入。</summary>
public sealed class MatrixConditionSampleTests
{
    private const string Frame = """{"AggregateValue":3.5,"RowIndex":2,"ColumnIndex":1}""";
    private static ReportDocument Report() => new()
    {
        DataSources = [new() { Name = "Host", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [new() { Name = "V" }] }],
        Parameters = [new() { Name = "Threshold", DataType = "Decimal", DefaultValue = "3" }],
    };

    /// <summary>支持矩阵当前名称的三个正式成员及模板默认参数，真实false也是成功。</summary>
    [Theory]
    [InlineData("Matrix1.AggregateValue > 3", true)]
    [InlineData("Matrix1.AggregateValue > 4", false)]
    [InlineData("Matrix1.RowIndex == 2 && Matrix1.ColumnIndex == 1", true)]
    [InlineData("[Matrix1.RowIndex] == 2", true)]
    [InlineData("Matrix1.AggregateValue > [Parameters.Threshold]", true)]
    [InlineData("Matrix1.RowIndex % 2 == 0", true)]
    [InlineData("\"Other.RowIndex\" == \"Other.RowIndex\"", true)]
    public async Task ActualMatrixVariablesProduceBoolean(string expression, bool expected)
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", expression, Frame);
        Assert.True(result.Succeeded, result.Error); Assert.Equal(expected.ToString(), result.DisplayValue, ignoreCase: true);
    }

    /// <summary>显式null不同于缺失、0和文本，大小写沿变量与帧声明规则处理。</summary>
    [Fact]
    public async Task ExplicitNullFrameIsNotZero()
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", "IsNull(matrix1.AggregateValue)",
            """{"aggregatevalue":null,"ROWINDEX":0,"ColumnIndex":0}""");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("true", result.DisplayValue, ignoreCase: true);
    }

    /// <summary>不借行字段、其他矩阵、任意成员或真假转换；Value数值本身仍不能作为布尔条件。</summary>
    [Theory]
    [InlineData("Other.RowIndex > 1")][InlineData("Matrix1.Unknown > 1")][InlineData("Value")]
    [InlineData("[Fields.V] > 1")][InlineData("Sum([Fields.V]) > 1")]
    [InlineData("System.IO.File.ReadAllText(\"不得读取\")")][InlineData("Matrix1.RowIndex = 1")]
    [InlineData("Matrix1.AggregateValue")][InlineData("\"true\"")][InlineData("null")]
    public async Task UnsafeOrNonBooleanExpressionFails(string expression)
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", expression, Frame);
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue); Assert.NotEmpty(result.Error!);
    }

    /// <summary>帧必须显式且无歧义；拒绝未知/重复属性、隐式类型、负数/非整数/溢出和伪装文件路径。</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"RowIndex\":0,\"ColumnIndex\":0}")]
    [InlineData("{\"AggregateValue\":null,\"ColumnIndex\":0}")]
    [InlineData("{\"AggregateValue\":0,\"RowIndex\":0,\"ColumnIndex\":0,\"rowindex\":1}")]
    [InlineData("{\"AggregateValue\":0,\"RowIndex\":0,\"ColumnIndex\":0,\"V\":1}")]
    [InlineData("{\"AggregateValue\":0,\"RowIndex\":-1,\"ColumnIndex\":0}")]
    [InlineData("{\"AggregateValue\":0,\"RowIndex\":0,\"ColumnIndex\":0.5}")]
    [InlineData("{\"AggregateValue\":0,\"RowIndex\":2147483648,\"ColumnIndex\":0}")]
    [InlineData("{\"AggregateValue\":1e999,\"RowIndex\":0,\"ColumnIndex\":0}")]
    [InlineData("{\"AggregateValue\":\"3\",\"RowIndex\":0,\"ColumnIndex\":0}")]
    [InlineData("{\"AggregateValue\":true,\"RowIndex\":0,\"ColumnIndex\":0}")]
    [InlineData("[]")][InlineData("C:/不得读取.json")]
    public async Task InvalidFrameNeverDefaultsOrReads(string json)
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", "true", json);
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue); Assert.NotEmpty(result.Error!);
    }

    /// <summary>名称不是脚本片段，子集边界明确拒绝空白、点号、超长及非ASCII名称，不改真实引擎命名能力。</summary>
    [Theory]
    [InlineData("")][InlineData("A.B")][InlineData("矩阵1")]
    public async Task UnsupportedNamesFailExplicitly(string name)
    {
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), name, "true", Frame);
        Assert.False(result.Succeeded); Assert.Contains("名称", result.Error);
    }

    /// <summary>预取消仍抛取消，不作为条件false或失败记录；长度边界与普通模式共用。</summary>
    [Fact]
    public async Task CancellationAndLengthLimitsRemainShared()
    {
        using CancellationTokenSource cancelled = new(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", "true", Frame, cancelled.Token));
        Assert.False((await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", new string('1', 2049), Frame)).Succeeded);
        Assert.False((await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), "Matrix1", "true", new string(' ', 32769))).Succeeded);
        Assert.False((await DesignerExpressionSample.EvaluateMatrixConditionAsync(Report(), new string('A', 129), "true", Frame)).Succeeded);
    }

    /// <summary>新增矩阵能力只在显式新入口开放，不让普通行或普通条件试算偷偷借聚合帧。</summary>
    [Fact]
    public async Task OrdinaryModesDoNotAcquireMatrixVariables()
    {
        Assert.False((await DesignerExpressionSample.EvaluateAsync(Report(), "Host", "Matrix1.RowIndex == 2", Frame)).Succeeded);
        Assert.False((await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Host", "Matrix1.AggregateValue > 1", Frame)).Succeeded);
    }

    /// <summary>实际聚合计算后用同条件产出HTML，与显式手工帧结论一致；样例API不写模板或保存点。</summary>
    [Theory]
    [InlineData(5, true)][InlineData(10, false)]
    public async Task SyntheticCompletePreviewMatchesSampleAndSampleDoesNotPersist(int threshold, bool expected)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行" });
        string expression = $"Matrix1.AggregateValue > {threshold}";
        MatrixObject matrix = new() { Name = "Matrix1", DataSourceName = "Rows", Width = 80, Height = 20,
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]",
            Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = [new() { Condition = expression, Background = "#fedcba" }] } } } };
        page.Bands.Add(new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] });
        string before = await state.CaptureSavePointAsync();
        var result = await DesignerExpressionSample.EvaluateMatrixConditionAsync(state.Report, "Matrix1", expression,
            """{"AggregateValue":7,"RowIndex":0,"ColumnIndex":0}""");
        Assert.True(result.Succeeded, result.Error); Assert.Equal(expected.ToString(), result.DisplayValue, ignoreCase: true);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":3},{"R":"A","C":"B","V":4}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html);
        Assert.Equal(expected, html.Contains("#fedcba", StringComparison.Ordinal)); Assert.Null(state.ErrorMessage);
    }
}

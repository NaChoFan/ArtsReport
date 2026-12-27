using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证交叉表大数平均、聚合桶合并权重及非法浮点值，避免非有限结果进入输出端。</summary>
public sealed class MatrixNumericTests
{
    /// <summary>有效平均不应因中间求和或相反符号差值溢出；同桶与跨桶总计使用同一稳定策略。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task AverageOfExtremeFiniteValuesRemainsFinite(bool separateBuckets, bool oppositeSigns)
    {
        double result = await AggregateAsync(MatrixAggregateKind.Average,
            [double.MaxValue, oppositeSigns ? -double.MaxValue : double.MaxValue], separateBuckets);
        Assert.True(double.IsFinite(result));
        Assert.Equal(oppositeSigns ? 0 : double.MaxValue, result);
    }

    /// <summary>总计平均按原记录数量加权，不能平均各桶的平均值。</summary>
    [Fact]
    public async Task AverageMergesUnequalBucketCountsWithOriginalWeights()
        => Assert.Equal(20, await AggregateAsync(MatrixAggregateKind.Average, [10, 10, 40], false, true));

    /// <summary>非有限输入必须明确拒绝，不能输出NaN/Infinity文字并假装成功。</summary>
    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(double.NegativeInfinity)]
    public async Task NonFiniteInputIsRejected(double value)
        => await Assert.ThrowsAsync<ReportLayoutException>(() => AggregateAsync(MatrixAggregateKind.Sum, [value], false));

    /// <summary>求和真实超出double范围时明确失败，同桶累加和跨桶总计均受门禁约束。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SumOverflowIsRejected(bool separateBuckets)
        => await Assert.ThrowsAsync<ReportLayoutException>(() => AggregateAsync(MatrixAggregateKind.Sum, [double.MaxValue, double.MaxValue], separateBuckets));

    private static async Task<double> AggregateAsync(MatrixAggregateKind kind, double[] values, bool separateBuckets, bool unequalBuckets = false)
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 32,
            Components = [new MatrixObject { Name = "NumericMatrix", Width = 120, Height = 32, DataSourceName = "Rows",
                RowExpression = "[Fields.Row]", ColumnExpression = "[Fields.Column]", ValueExpression = "[Fields.Value]", AggregateKind = kind }] }] }] };
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", values.Select((value, index) => new ReportDataRow(new Dictionary<string, object?>
        {
            ["Row"] = "R", ["Column"] = separateBuckets ? "C" + index : unequalBuckets && index == values.Length - 1 ? "C2" : "C1", ["Value"] = value
        })).ToArray()));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        return double.Parse(table.Rows[^1].Cells[^1].Text, NumberStyles.Any, CultureInfo.CurrentCulture);
    }
}

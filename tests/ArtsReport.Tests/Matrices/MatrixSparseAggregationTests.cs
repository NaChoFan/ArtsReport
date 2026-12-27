using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>双轴稀疏交叉表逐格验证明细、双向小计、空值及原始记录权重。</summary>
public sealed class MatrixSparseAggregationTests
{
    /// <summary>独立按原记录筛选计算7×7数值块，含空桶、仅null桶和不同桶记录数量。</summary>
    [Theory]
    [InlineData(MatrixAggregateKind.Sum)] [InlineData(MatrixAggregateKind.Count)] [InlineData(MatrixAggregateKind.Average)]
    [InlineData(MatrixAggregateKind.Minimum)] [InlineData(MatrixAggregateKind.Maximum)]
    public async Task SparseBothAxisSubtotalsMatchOriginalRecords(MatrixAggregateKind kind)
    {
        Point[] points = [new("B", "y", "D", "v", 80), new("A", "x", "C", "v", 10), new("A", "y", "D", "u", null),
            new("B", "x", "C", "u", 40), new("A", "x", "C", "v", 20), new("B", "y", "D", "v", 160)];
        MatrixObject matrix = new() { Width = 150, Height = 20, DataSourceName = "Rows", ValueExpression = "[Fields.Amount]", AggregateKind = kind,
            ExcelNumberFormat = "0.00", EmptyCellText = "∅", ShowSubtotals = true, ShowColumnSubtotals = true,
            RowDimensions = [new() { Expression = "[Fields.RP]", SortDirection = ReportSortDirection.Ascending }, new() { Expression = "[Fields.RL]", SortDirection = ReportSortDirection.Ascending }],
            ColumnDimensions = [new() { Expression = "[Fields.CP]", SortDirection = ReportSortDirection.Ascending }, new() { Expression = "[Fields.CL]", SortDirection = ReportSortDirection.Ascending }] };
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", points.Select(point => new ReportDataRow(new Dictionary<string, object?>
            { ["RP"] = point.RP, ["RL"] = point.RL, ["CP"] = point.CP, ["CL"] = point.CL, ["Amount"] = point.Amount }))));
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 100, Components = [matrix] }] }] };
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        TableLayoutContent table = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        (string? Parent, string? Leaf)[] rowAxis = [("A", "x"), ("A", "y"), ("A", null), ("B", "x"), ("B", "y"), ("B", null), (null, null)];
        (string? Parent, string? Leaf)[] columnAxis = [("C", "u"), ("C", "v"), ("C", null), ("D", "u"), ("D", "v"), ("D", null), (null, null)];
        Assert.Equal(9, table.Rows.Count);
        for (int row = 0; row < rowAxis.Length; row++)
            for (int column = 0; column < columnAxis.Length; column++)
            {
                Point[] selected = points.Where(point => Matches(rowAxis[row], point.RP, point.RL) && Matches(columnAxis[column], point.CP, point.CL)).ToArray();
                double? expected = Calculate(selected, kind);
                TableLayoutCell cell = table.Rows[row + 2].Cells[column + 2];
                Assert.Equal(expected?.ToString("0.##", CultureInfo.CurrentCulture) ?? "∅", cell.Text);
                Assert.Equal(expected, cell.NumericValue);
                Assert.Equal(expected is null ? null : "0.00", cell.FormatString);
            }
    }

    private static bool Matches((string? Parent, string? Leaf) filter, string parent, string leaf) =>
        (filter.Parent is null || filter.Parent == parent) && (filter.Leaf is null || filter.Leaf == leaf);

    /// <summary>直接按原始记录计算，Count计入null，其他聚合忽略null；平均按记录而非桶等权。</summary>
    private static double? Calculate(Point[] points, MatrixAggregateKind kind)
    {
        if (kind == MatrixAggregateKind.Count) return points.Length;
        double[] values = points.Where(point => point.Amount is not null).Select(point => point.Amount!.Value).ToArray();
        if (values.Length == 0) return null;
        return kind switch { MatrixAggregateKind.Average => values.Average(), MatrixAggregateKind.Minimum => values.Min(),
            MatrixAggregateKind.Maximum => values.Max(), _ => values.Sum() };
    }

    private sealed record Point(string RP, string RL, string CP, string CL, double? Amount);
}

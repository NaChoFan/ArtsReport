using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证大批交错三级维度在行列轴的连续组范围与重复枚举聚合正确性。</summary>
public sealed class MatrixGroupRangeTests
{
    /// <summary>30/300父组的交错三级数据逐项核对全部小计及总计，不能重复或遗漏范围。</summary>
    [Theory]
    [InlineData(false, MatrixAggregateKind.Sum, 30)] [InlineData(true, MatrixAggregateKind.Sum, 30)]
    [InlineData(false, MatrixAggregateKind.Average, 30)] [InlineData(true, MatrixAggregateKind.Average, 30)]
    [InlineData(false, MatrixAggregateKind.Minimum, 30)] [InlineData(true, MatrixAggregateKind.Minimum, 30)]
    [InlineData(false, MatrixAggregateKind.Maximum, 30)] [InlineData(true, MatrixAggregateKind.Maximum, 30)]
    [InlineData(false, MatrixAggregateKind.Count, 30)] [InlineData(true, MatrixAggregateKind.Count, 30)]
    [InlineData(false, MatrixAggregateKind.Sum, 300)] [InlineData(true, MatrixAggregateKind.Sum, 300)]
    public async Task LargeHierarchyClosesExactRangesOnBothAxes(bool columns, MatrixAggregateKind kind, int parentCount)
    {
        MatrixObject matrix = new() { Width = 150, Height = 20, DataSourceName = "Rows", RowExpression = "[Fields.Fixed]", ColumnExpression = "[Fields.Fixed]",
            ValueExpression = "[Fields.Amount]", AggregateKind = kind, ShowSubtotals = true, ShowColumnSubtotals = true };
        List<MatrixDimensionDefinition> dimensions =
        [new() { Expression = "[Fields.Parent]", SortDirection = ReportSortDirection.None },
         new() { Expression = "[Fields.Middle]", SortDirection = ReportSortDirection.Ascending },
         new() { Expression = "[Fields.Leaf]", SortDirection = ReportSortDirection.Ascending }];
        if (columns) matrix.ColumnDimensions = dimensions; else matrix.RowDimensions = dimensions;
        List<ReportDataRow> rows = [];
        // 各父路径在输入中被完全交错，先完成层级排序才能使用连续范围。
        for (int leaf = 3; leaf >= 1; leaf--)
            for (int middle = 3; middle >= 0; middle--)
                for (int parent = 0; parent < parentCount; parent++)
                    rows.Add(new(new Dictionary<string, object?> { ["Fixed"] = "固定", ["Parent"] = $"P{parent:00}", ["Middle"] = middle,
                        ["Leaf"] = leaf, ["Amount"] = Amount(parent, middle, leaf) }));
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", rows));
        BasicReportExpressionEvaluator evaluator = new();
        ReportDocument report = new() { Pages = [new() { Settings = new() { Height = 100000 }, Bands =
            [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components = [matrix] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        TableLayoutContent table = Assert.IsType<TableLayoutContent>(Assert.Single(Assert.Single(layout.Pages).Bands).Components[0].Content);
        List<string> expected = [];
        for (int parent = 0; parent < parentCount; parent++)
        {
            for (int middle = 0; middle < 4; middle++)
            {
                for (int leaf = 1; leaf <= 3; leaf++) expected.Add(Aggregate([Amount(parent, middle, leaf)], kind));
                expected.Add(Aggregate(Enumerable.Range(1, 3).Select(leaf => Amount(parent, middle, leaf)), kind));
            }
            expected.Add(Aggregate(Enumerable.Range(0, 4).SelectMany(middle => Enumerable.Range(1, 3).Select(leaf => Amount(parent, middle, leaf))), kind));
        }
        expected.Add(Aggregate(rows.Select(row => Convert.ToDouble(row.Get("Amount"), CultureInfo.InvariantCulture)), kind));
        if (columns)
        {
            Assert.Equal(expected, table.Rows[3].Cells.Skip(1).Select(cell => cell.Text));
            Assert.Equal(expected, table.Rows[4].Cells.Skip(1).Select(cell => cell.Text));
            Assert.Equal(parentCount, table.Rows[0].Cells.Count(cell => cell.Text.EndsWith(" 小计", StringComparison.Ordinal)));
            Assert.Equal(parentCount * 4, table.Rows[1].Cells.Count(cell => cell.Text.EndsWith(" 小计", StringComparison.Ordinal)));
        }
        else
        {
            Assert.Equal(expected, table.Rows.Skip(1).Select(row => row.Cells[3].Text));
            Assert.Equal(expected, table.Rows.Skip(1).Select(row => row.Cells[4].Text));
            Assert.Equal(parentCount, table.Rows.Count(row => row.Cells[0].Text.EndsWith(" 小计", StringComparison.Ordinal)));
            Assert.Equal(parentCount * 4, table.Rows.Count(row => row.Cells[1].Text.EndsWith(" 小计", StringComparison.Ordinal)));
        }
        Assert.Null(context.CurrentRow);
        Assert.Equal(parentCount * 12, rows.Count);
    }

    private static double Amount(int parent, int middle, int leaf) => (parent + 1) * 100 + middle * 10 + leaf;

    /// <summary>测试期望独立按原记录计算，不调用生产聚合桶。</summary>
    private static string Aggregate(IEnumerable<double> values, MatrixAggregateKind kind)
    {
        double[] items = values.ToArray();
        double result = kind switch { MatrixAggregateKind.Count => items.Length, MatrixAggregateKind.Average => items.Average(),
            MatrixAggregateKind.Minimum => items.Min(), MatrixAggregateKind.Maximum => items.Max(), _ => items.Sum() };
        return result.ToString("0.##", CultureInfo.CurrentCulture);
    }
}

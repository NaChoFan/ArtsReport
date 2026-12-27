using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证交错输入和父级None排序时，交叉表仍按层级连续展开且只产生一次父组小计。</summary>
public sealed class MatrixHierarchyOrderTests
{
    /// <summary>子级排序只在父级内部应用，不得把不同父组打散后重复生成全组小计。</summary>
    [Theory]
    [InlineData(false, ReportSortDirection.None)]
    [InlineData(false, ReportSortDirection.Ascending)]
    [InlineData(false, ReportSortDirection.Descending)]
    [InlineData(true, ReportSortDirection.None)]
    [InlineData(true, ReportSortDirection.Ascending)]
    [InlineData(true, ReportSortDirection.Descending)]
    public async Task InterleavedParentsRemainContiguousWithOneSubtotal(bool columns, ReportSortDirection childSort)
    {
        MatrixObject matrix = new() { Width = 120, Height = 70, DataSourceName = "Rows", ValueExpression = "[Fields.Amount]",
            RowExpression = "[Fields.Fixed]", ColumnExpression = "[Fields.Fixed]", ShowSubtotals = true, ShowColumnSubtotals = true };
        List<MatrixDimensionDefinition> dimensions =
        [new() { Expression = "[Fields.Parent]", SortDirection = ReportSortDirection.None },
         new() { Expression = "[Fields.Child]", SortDirection = childSort }];
        if (columns) { matrix.ColumnExpression = null; matrix.ColumnDimensions = dimensions; }
        else { matrix.RowExpression = null; matrix.RowDimensions = dimensions; }
        var table = await BuildAsync(matrix, [Row("B", 10, 1), Row("A", 2, 2), Row("B", 2, 4), Row("A", 10, 8)]);
        string[] detailValues = childSort == ReportSortDirection.Ascending ? ["4", "1", "2", "8"]
            : childSort == ReportSortDirection.Descending ? ["1", "4", "8", "2"] : ["1", "4", "2", "8"];
        string[] expectedValues = [detailValues[0], detailValues[1], "5", detailValues[2], detailValues[3], "10", "15"];
        if (columns)
        {
            Assert.Equal(new[] { "B", "B 小计", "A", "A 小计", "" }, table.Rows[0].Cells.Skip(1).Select(cell => cell.Text));
            Assert.Equal(new[] { 2, 1, 2, 1, 1 }, table.Rows[0].Cells.Skip(1).Select(cell => cell.ColumnSpan));
            Assert.Equal(expectedValues, table.Rows[2].Cells.Skip(1).Select(cell => cell.Text));
            Assert.Equal(expectedValues, table.Rows[3].Cells.Skip(1).Select(cell => cell.Text));
        }
        else
        {
            Assert.Equal(new[] { "B", "B", "B 小计", "A", "A", "A 小计", "合计" },
                table.Rows.Skip(1).Select(row => row.Cells[0].Text));
            Assert.Equal(expectedValues, table.Rows.Skip(1).Select(row => row.Cells[2].Text));
            Assert.Equal(expectedValues, table.Rows.Skip(1).Select(row => row.Cells[3].Text));
        }
    }

    /// <summary>三层输入交错时，每一级父组仅关闭一次，跨父组同名子组仍保持独立身份。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ThreeLevelsCloseEachParentOnceAndKeepIndependentSubtotals(bool columns)
    {
        MatrixObject matrix = new() { Width = 120, Height = 120, DataSourceName = "Rows", ValueExpression = "[Fields.Amount]",
            RowExpression = "[Fields.Fixed]", ColumnExpression = "[Fields.Fixed]", ShowSubtotals = true, ShowColumnSubtotals = true };
        List<MatrixDimensionDefinition> dimensions =
        [new() { Expression = "[Fields.Parent]" }, new() { Expression = "[Fields.Middle]" },
         new() { Expression = "[Fields.Child]", SortDirection = ReportSortDirection.Ascending }];
        if (columns) { matrix.ColumnExpression = null; matrix.ColumnDimensions = dimensions; }
        else { matrix.RowExpression = null; matrix.RowDimensions = dimensions; }
        var table = await BuildAsync(matrix, [Row("B", 10, 1, "X"), Row("A", 2, 2, "X"),
            Row("B", 2, 4, "Y"), Row("B", 2, 8, "X"), Row("A", 10, 16, "X"), Row("A", 10, 32, "Y")]);
        string[] expected = ["8", "1", "9", "4", "4", "13", "2", "16", "18", "32", "32", "50", "63"];
        if (columns)
        {
            Assert.Equal(expected, table.Rows[3].Cells.Skip(1).Select(cell => cell.Text));
            Assert.Equal(expected, table.Rows[4].Cells.Skip(1).Select(cell => cell.Text));
            Assert.Single(table.Rows[0].Cells, cell => cell.Text == "B 小计");
            Assert.Single(table.Rows[0].Cells, cell => cell.Text == "A 小计");
            Assert.Equal(2, table.Rows[1].Cells.Count(cell => cell.Text == "X 小计"));
            Assert.Equal(2, table.Rows[1].Cells.Count(cell => cell.Text == "Y 小计"));
        }
        else
        {
            Assert.Equal(expected, table.Rows.Skip(1).Select(row => row.Cells[3].Text));
            Assert.Equal(expected, table.Rows.Skip(1).Select(row => row.Cells[4].Text));
            Assert.Single(table.Rows, row => row.Cells[0].Text == "B 小计");
            Assert.Single(table.Rows, row => row.Cells[0].Text == "A 小计");
            Assert.Equal(2, table.Rows.Count(row => row.Cells[1].Text == "X 小计"));
            Assert.Equal(2, table.Rows.Count(row => row.Cells[1].Text == "Y 小计"));
        }
    }

    private static async Task<TableLayoutContent> BuildAsync(MatrixObject matrix, ReportDataRow[] rows)
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 120, Components = [matrix] }] }] };
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", rows));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        return Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
    }

    private static ReportDataRow Row(string parent, int child, int amount, string middle = "") => new(new Dictionary<string, object?>
        { ["Parent"] = parent, ["Middle"] = middle, ["Child"] = child, ["Amount"] = amount, ["Fixed"] = "固定" });
}

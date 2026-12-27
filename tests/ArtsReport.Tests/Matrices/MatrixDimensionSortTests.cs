using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证Matrix原始维度排序，不把数值和日期先转换成展示文字后再排序。</summary>
public sealed class MatrixDimensionSortTests
{
    /// <summary>行列轴、升降序均按数值排序；数字外观的字符串仍是文本，不能改变编号语义。</summary>
    [Theory]
    [InlineData(false, false, false)] [InlineData(false, true, false)]
    [InlineData(true, false, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(true, false, true)]
    public async Task NumericDimensionsAndNumericTextHaveDifferentSortSemantics(bool columns, bool descending, bool text)
    {
        object[] values = text ? ["10", "2", "1"] : [10, 2, 1];
        string[] expected = text ? ["1", "10", "2"] : ["1", "2", "10"];
        if (descending) Array.Reverse(expected);
        Assert.Equal(expected, await GetLabelsAsync(values, columns, descending));
    }

    /// <summary>日期按实际日期先后排序，展示仍使用现有区域格式；None顺序不由类型排序改变。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DateDimensionsUseChronologicalOrder(bool columns)
    {
        DateTime[] dates = [new(2026, 12, 1), new(2026, 2, 1), new(2025, 12, 1)];
        Assert.Equal(dates.OrderBy(date => date).Select(date => Convert.ToString(date, CultureInfo.CurrentCulture)),
            await GetLabelsAsync(dates.Cast<object>().ToArray(), columns, false));
    }

    /// <summary>混合维度按类型分类构成一致顺序，不能出现数值比较与字符串比较形成循环。</summary>
    [Fact]
    public async Task MixedNumericAndTextValuesUseConsistentCategories()
        => Assert.Equal(new[] { "2", "10", "15" }, await GetLabelsAsync(["15", 10, 2], false, false));

    /// <summary>空值、数据库空值和空串都按既有占位文字排序，不突然排到所有维度前面。</summary>
    [Theory]
    [InlineData(false, 0)] [InlineData(false, 1)] [InlineData(false, 2)]
    [InlineData(true, 0)] [InlineData(true, 1)] [InlineData(true, 2)]
    public async Task EmptyDimensionsKeepPlaceholderTextOrder(bool columns, int emptyKind)
    {
        object? empty = emptyKind switch { 0 => null, 1 => DBNull.Value, _ => string.Empty };
        Assert.Equal(new[] { "A", "Z" }, await GetLabelsAsync([empty, "A"], columns, false));
    }

    /// <summary>未指定排序保持首次出现顺序，即使维度是原始数值。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NoSortPreservesFirstSeenOrder(bool columns)
        => Assert.Equal(new[] { "10", "2", "1" }, await GetLabelsAsync([10, 2, 1], columns, false, true));

    /// <summary>带不同时区偏移的日期按时间点而非钟面文字排序，并可与UTC日期混用。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OffsetAndUtcDatesUseTheSameTimeline(bool columns)
    {
        object[] values = [new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.FromHours(8)),
            new DateTime(2026, 1, 1, 2, 0, 0, DateTimeKind.Utc),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)];
        Assert.Equal(new[] { values[2], values[0], values[1] }.Select(value => Convert.ToString(value, CultureInfo.CurrentCulture)),
            await GetLabelsAsync(values, columns, false));
    }

    private static async Task<string[]> GetLabelsAsync(object?[] values, bool columns, bool descending, bool noSort = false)
    {
        MatrixObject matrix = new() { Width = 120, Height = 40, DataSourceName = "Rows", ValueExpression = "[Fields.Amount]",
            RowExpression = "[Fields.Fixed]", ColumnExpression = "[Fields.Fixed]", NullDimensionText = "Z", ShowRowTotals = false, ShowColumnTotals = false };
        MatrixDimensionDefinition dimension = new() { Expression = "[Fields.Value]", SortDirection = noSort ? ReportSortDirection.None : descending ? ReportSortDirection.Descending : ReportSortDirection.Ascending };
        if (columns) { matrix.ColumnExpression = null; matrix.ColumnDimensions.Add(dimension); }
        else { matrix.RowExpression = null; matrix.RowDimensions.Add(dimension); }
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 40, Components = [matrix] }] }] };
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", values.Select(value => new ReportDataRow(new Dictionary<string, object?>
            { ["Fixed"] = "固定", ["Value"] = value, ["Amount"] = 1 })).ToArray()));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        return columns ? table.Rows[0].Cells.Skip(1).Select(cell => cell.Text).ToArray()
            : table.Rows.Skip(1).Select(row => row.Cells[0].Text).ToArray();
    }
}

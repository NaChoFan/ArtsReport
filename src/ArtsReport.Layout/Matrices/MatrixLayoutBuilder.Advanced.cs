using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>按父组分段，将已经计算的小计行置于子项之前，并用一列显示两级名称。这里只改变排版，不重新读取或聚合数据。</summary>
    /// <param name="table">尚未合并行标题的网格。</param>
    /// <param name="matrix">两级分组及子项显示策略。</param>
    /// <param name="token">逐行处理时检查取消。</param>
    /// <exception cref="ReportLayoutException">编辑后维度或汇总设置不再满足两层阶梯结构。</exception>
    private static void ArrangeSteppedRows(TableLayoutContent table, MatrixObject matrix, CancellationToken token)
    {
        if (table.HeaderColumnCount != 2 || table.HeaderRowCount != 1 || !matrix.UseNativeRowHeaders ||
            !matrix.ShowSubtotals || matrix.RowMeasures.Count > 0 || table.Rows[0].Cells[0].ColumnSpan > 1)
            throw new ReportLayoutException($"Matrix {matrix.Name} 的阶梯行要求两级行、一层列、原生行标题、行小计和单个指标。");
        var rows = table.Rows;
        var ordered = new List<TableLayoutRow>(rows.Count) { rows[0] };
        rows[0].Cells.RemoveAt(1);
        int firstChild = 1;
        int end = rows.Count - (matrix.ShowColumnTotals ? 1 : 0);
        for (int index = 1; index < end; index++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[index];
            if (row.MatrixSubtotalLevel == 0)
            {
                row.Cells.RemoveAt(1);
                ordered.Add(row);
                for (int child = firstChild; child < index; child++) ordered.Add(rows[child]);
                firstChild = index + 1;
                continue;
            }
            row.Cells.RemoveAt(0);
            if (matrix.ShowChildMonthNames && int.TryParse(row.Cells[0].Text, out int month) && month is >= 1 and <= 12)
                row.Cells[0].Text = CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month);
        }
        if (firstChild != end) throw new ReportLayoutException($"Matrix {matrix.Name} 缺少阶梯行父组合计。");
        if (matrix.ShowColumnTotals)
        {
            rows[^1].Cells.RemoveAt(1);
            ordered.Add(rows[^1]);
        }
        table.Rows = ordered;
        table.HeaderColumnCount = 1;
        table.MatrixColumnSizes.RemoveAt(1);
        if (table.ColumnWidths.Count > 0) table.ColumnWidths.RemoveAt(1);
    }

    /// <summary>对排序完成的单层列执行差额或比率计算。总计行使用相同位置的两个总计，不相加各行的比率。</summary>
    /// <param name="table">包含运行时原始聚合值的完整网格，尚未合并行标题。</param>
    /// <param name="matrix">比较项及格式配置。</param>
    /// <param name="keys">不含额外总计列的实际列键，顺序与输出一致。</param>
    /// <param name="token">逐列和逐行响应取消。</param>
    /// <exception cref="ReportLayoutException">维度、指标或列键要求不满足。</exception>
    private static void AppendComparisonColumns(TableLayoutContent table, MatrixObject matrix, List<DimensionKey> keys, CancellationToken token)
    {
        if (table.HeaderRowCount != 1 || matrix.RowMeasures.Count > 0)
            throw new ReportLayoutException($"Matrix {matrix.Name} 的比较列要求一层列维度和一个指标。");
        int left = table.HeaderColumnCount;
        foreach (var comparison in matrix.ColumnComparisons)
        {
            token.ThrowIfCancellationRequested();
            int target = comparison.UseLastPair ? keys.Count - 1 : 1;
            int baseline = target - 1;
            if (!string.IsNullOrEmpty(comparison.TargetKey) || !string.IsNullOrEmpty(comparison.BaselineKey))
            {
                if (string.IsNullOrEmpty(comparison.TargetKey) || string.IsNullOrEmpty(comparison.BaselineKey))
                    throw new ReportLayoutException($"Matrix {matrix.Name} 的目标列和基准列必须同时指定。");
                target = keys.FindIndex(key => key.Values[0] == comparison.TargetKey);
                baseline = keys.FindIndex(key => key.Values[0] == comparison.BaselineKey);
            }

            var header = CreateCell(comparison.Title);
            MatrixAppearanceResolver.Apply(header, comparison.Header ?? matrix.Appearance?.Headers.FirstOrDefault()?.Detail);
            table.Rows[0].Cells.Add(header);
            for (int index = 1; index < table.Rows.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var cells = table.Rows[index].Cells;
                var appearance = matrix.ShowColumnTotals && index == table.Rows.Count - 1
                    ? comparison.Total ?? comparison.Detail : comparison.Detail;
                double? value = null;
                if (target >= 0 && target < keys.Count && baseline >= 0 && baseline < keys.Count &&
                    cells[left + target].MatrixAggregateValue is double current &&
                    cells[left + baseline].MatrixAggregateValue is double previous && (!comparison.Ratio || previous != 0))
                    value = comparison.Ratio ? current / previous : current - previous;
                var cell = CreateCell(matrix.EmptyCellText);
                if (value is double result)
                {
                    if (!double.IsFinite(result)) throw new ReportLayoutException($"Matrix {matrix.Name} 的列比较结果超出有限数值范围。");
                    cell.Text = appearance?.NumberFormat is { } format
                        ? ReportValueFormatResolver.Format(result, format, null) : FormatAggregateValue(result, matrix);
                    cell.MatrixAggregateValue = result;
                    cell.NumericValue = result;
                    if (appearance?.NumberFormat is { } number) cell.FormatString = ReportNumberFormatResolver.ExcelFormat(number);
                }
                MatrixAppearanceResolver.Apply(cell, appearance);
                cells.Add(cell);
            }
            var size = comparison.Size ?? matrix.ColumnSizes?.Detail;
            table.MatrixColumnSizes.Add(size);
            if (table.ColumnWidths.Count > 0)
                table.ColumnWidths.Add(MatrixColumnWidthResolver.Resolve(size, table.ColumnWidths.ElementAtOrDefault(left), matrix.DataColumnMinWidth));
        }
    }
}

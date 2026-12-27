namespace ArtsReport.Layout;

/// <summary>统一处理原生角区与列汇总标题跨度，删除覆盖占位；正文坐标和数值不变。</summary>
internal static class MatrixColumnHeaderMerger
{
    /// <summary>按完整逻辑列计算表头覆盖，禁止删除非空文字或越过表头进入正文。</summary>
    internal static void Apply(TableLayoutContent table, CancellationToken cancellationToken)
    {
        int columns = GetHeaderColumnCount(table, cancellationToken);
        int[] occupiedUntil = new int[columns];
        for (int row = 0; row < table.HeaderRowCount; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<TableLayoutCell> cells = [];
            int column = 0;
            foreach (var cell in table.Rows[row].Cells)
            {
                cancellationToken.ThrowIfCancellationRequested();
                column = cell.MatrixHeaderColumn ?? column;
                int span = Math.Max(1, cell.ColumnSpan);
                if (column > columns - span || cell.RowSpan > table.HeaderRowCount - row)
                    throw new ReportLayoutException("Matrix列汇总标题跨度超出完整表头范围。");
                bool covered = occupiedUntil[column] > row;
                for (int index = column; index < column + span; index++)
                    if ((occupiedUntil[index] > row) != covered) throw new ReportLayoutException("Matrix列汇总占位与父标题跨度冲突。");
                if (covered)
                {
                    if (!cell.MatrixCornerCell && (!string.IsNullOrEmpty(cell.Text) || cell.NumericValue is not null || cell.RowSpan > 1))
                        throw new ReportLayoutException("Matrix列汇总标题不能覆盖非空文字或数值。");
                }
                else
                {
                    cells.Add(cell);
                    for (int index = column; index < column + span; index++) occupiedUntil[index] = row + Math.Max(1, cell.RowSpan);
                }
                column += span;
            }
            table.Rows[row].Cells = cells;
        }
    }

    /// <summary>角区仍含源覆盖占位时不能简单相加跨度，使用记录的源坐标计算实际列边界。</summary>
    private static int GetHeaderColumnCount(TableLayoutContent table, CancellationToken cancellationToken)
    {
        int maximum = 0;
        foreach (var row in table.Rows.Take(table.HeaderRowCount))
        {
            int column = 0;
            foreach (var cell in row.Cells)
            {
                cancellationToken.ThrowIfCancellationRequested();
                column = (cell.MatrixHeaderColumn ?? column) + Math.Max(1, cell.ColumnSpan);
                maximum = Math.Max(maximum, column);
            }
        }
        return maximum;
    }
}

namespace ArtsReport.Layout;

/// <summary>横纵分页共用跨行占位后的逻辑列定位，防止删除覆盖格后数值错位。</summary>
internal static class TableLayoutPositioner
{
    /// <summary>一次计算源表逻辑坐标，越界跨度明确拒绝；逐格检查取消。</summary>
    internal static List<List<(TableLayoutCell Cell, int Column)>> PlaceCells(TableLayoutContent table, int columns, CancellationToken cancellationToken)
    {
        List<List<(TableLayoutCell Cell, int Column)>> result = [];
        int[] occupiedUntil = new int[columns];
        for (int row = 0; row < table.Rows.Count; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<(TableLayoutCell Cell, int Column)> positions = [];
            int column = 0;
            foreach (var cell in table.Rows[row].Cells)
            {
                cancellationToken.ThrowIfCancellationRequested();
                while (column < columns && occupiedUntil[column] > row) column++;
                int span = Math.Max(1, cell.ColumnSpan);
                if (column > columns - span) throw new ReportLayoutException("合并单元格的逻辑列超出分页范围。");
                if (cell.RowSpan > table.Rows.Count - row) throw new ReportLayoutException("跨行单元格超出实际行数，不能进行分页。");
                positions.Add((cell, column));
                int until = row + Math.Min(Math.Max(1, cell.RowSpan), table.Rows.Count - row);
                for (int index = column; index < column + span; index++) occupiedUntil[index] = Math.Max(occupiedUntil[index], until);
                column += span;
            }
            result.Add(positions);
        }
        return result;
    }
}

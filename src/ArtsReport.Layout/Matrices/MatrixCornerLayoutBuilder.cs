using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>恢复二维角区的已求值锚点；保留源模板覆盖格，输出端只消费统一合并后的布局。</summary>
internal static class MatrixCornerLayoutBuilder
{
    /// <summary>记录全表头源坐标，每个源角区格求值一次再隐藏覆盖格；跨度截断，不跨入列标题或正文。</summary>
    internal static void Apply(TableLayoutContent table, MatrixObject matrix, ReportLayoutOptions options)
    {
        int[] occupiedUntil = new int[table.HeaderColumnCount];
        for (int row = 0; row < table.HeaderRowCount; row++)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            var cells = table.Rows[row].Cells;
            int column = 0;
            foreach (var cell in cells)
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                cell.MatrixHeaderColumn = column;
                column += Math.Max(1, cell.ColumnSpan);
            }
            for (int index = 0; index < table.HeaderColumnCount; index++)
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                var source = matrix.Appearance?.Headers.ElementAtOrDefault(row)?.RowHeaders.ElementAtOrDefault(index);
                TableLayoutCell resolved;
                try
                {
                    // 即使随后被合并覆盖也按历史政策求值一次；观察只增加源位置，不跳过失败格。
                    resolved = source is null ? cells[index].CloneForPagination() : ReportComponentLayoutFactory.CreateTableCell(source, options,
                        fragmentFailure: options.MatrixCornerExpressionFailure is null ? null : (ordinal, character, error) =>
                            options.MatrixCornerExpressionFailure(matrix, $"Appearance/Headers/{row + 1}/RowHeaders/{index + 1}", (ordinal, character), error));
                }
                catch (Exception error) when (source is not null && options.MatrixExpressionFailure is not null && ReportComponentLayoutFactory.CanObserveFailure(error))
                {
                    options.MatrixExpressionFailure(matrix, $"Appearance/Headers/{row + 1}/RowHeaders/{index + 1}", error);
                    throw;
                }
                TableLayoutCell cell;
                if (occupiedUntil[index] > row) cell = new() { Text = string.Empty, ColumnSpan = 1, RowSpan = 1 };
                else
                {
                    if (source is not null && (source.ColumnSpan < 1 || source.RowSpan < 1)) throw new ReportLayoutException("Matrix角区跨度必须为正整数。");
                    cell = resolved;
                    cell.ColumnSpan = Math.Min(Math.Max(1, cell.ColumnSpan), table.HeaderColumnCount - index);
                    cell.RowSpan = Math.Min(Math.Max(1, cell.RowSpan), table.HeaderRowCount - row);
                    for (int covered = index; covered < index + cell.ColumnSpan; covered++) occupiedUntil[covered] = row + cell.RowSpan;
                }
                cell.MatrixHeaderColumn = index;
                cell.MatrixCornerCell = true;
                cells[index] = cell;
            }
        }
    }
}

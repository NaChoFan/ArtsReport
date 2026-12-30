using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>在完整正文角色和聚合物化后计算条件，不借用宿主Band的记录或组上下文。</summary>
internal static class MatrixHighlightResolver
{
    /// <summary>按实际正文行列序号应用角色条件，异常或取消恢复全部外层上下文，不写回模板。</summary>
    public static void Apply(TableLayoutContent table, MatrixObject matrix, string sourceName, ReportLayoutOptions options, IReadOnlyList<object?[]> columnPaths)
    {
        ReportExecutionContext context = options.ExecutionContext;
        var previousFrame = context.CurrentMatrixCell; var previousRow = context.CurrentRow;
        var previousGroup = context.CurrentGroupRows; string? previousSource = context.CurrentDataSourceName;
        var paths = options.MatrixExpressionFailure is null ? null : GetSourcePaths(matrix.Appearance);
        try
        {
            context.CurrentRow = null; context.CurrentGroupRows = null; context.CurrentDataSourceName = sourceName;
            for (int row = 0; row < table.Rows.Count; row++)
            {
                int column = 0;
                foreach (TableLayoutCell cell in table.Rows[row].Cells)
                {
                    options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    if (cell.MatrixTemplate is TableCell template && template.ConditionalFormats.Count > 0)
                    {
                        if (row < table.HeaderRowCount || column < table.HeaderColumnCount) throw new ReportLayoutException("Matrix表头/行标题条件上下文尚未支持。");
                        int index = column - table.HeaderColumnCount;
                        context.CurrentMatrixCell = new() { Name = matrix.Name, RowIndex = row - table.HeaderRowCount,
                            ColumnIndex = index, AggregateValue = cell.MatrixAggregateValue,
                            RowValues = table.Rows[row].MatrixDimensionValues, ColumnValues = index < columnPaths.Count ? columnPaths[index] : [] };
                        TableCellHighlightResolver.Apply(cell, template.ConditionalFormats, options,
                            paths is null ? null : (ordinal, failure) => options.MatrixExpressionFailure!(matrix,
                                $"{paths.GetValueOrDefault(template, "Appearance/未定位源格")}/ConditionalFormats/{ordinal + 1}/Condition", failure));
                    }
                    column += Math.Max(1, cell.ColumnSpan);
                }
            }
        }
        finally
        {
            context.CurrentMatrixCell = previousFrame; context.CurrentRow = previousRow;
            context.CurrentGroupRows = previousGroup; context.CurrentDataSourceName = previousSource;
        }
    }

    /// <summary>启用观察时一次性索引源格角色；同一对象复用于多个位置时只标共享，不按首次出现猜角色。</summary>
    private static Dictionary<TableCell, string> GetSourcePaths(MatrixAppearanceTemplate? appearance)
    {
        Dictionary<TableCell, string> result = new(ReferenceEqualityComparer.Instance);
        if (appearance is null) return result;
        AddRow(appearance.Detail, "Appearance/Detail");
        AddRow(appearance.Total, "Appearance/Total");
        for (int index = 0; index < appearance.Headers.Count; index++) AddRow(appearance.Headers[index], $"Appearance/Headers/{index + 1}");
        for (int index = 0; index < appearance.Subtotals.Count; index++) AddRow(appearance.Subtotals[index], $"Appearance/Subtotals/{index + 1}");
        return result;

        void AddRow(MatrixRowAppearance? row, string path)
        {
            if (row is null) return;
            Add(row.Detail, path + "/Detail"); Add(row.Total, path + "/Total");
            for (int index = 0; index < row.RowHeaders.Count; index++) Add(row.RowHeaders[index], $"{path}/RowHeaders/{index + 1}");
            for (int index = 0; index < row.Subtotals.Count; index++) Add(row.Subtotals[index], $"{path}/Subtotals/{index + 1}");
        }

        void Add(TableCell? cell, string path)
        {
            if (cell is not null && !result.TryAdd(cell, path)) result[cell] = "Appearance/共享源格";
        }
    }

}

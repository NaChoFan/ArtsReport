using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>把每个指标的数值交错放在同一分组下。列合并、页眉、横向分页及导出共同使用扩展后的物理网格。</summary>
    /// <param name="tables">经同一组排序和过滤的单指标表，首表已处理分组标题合并。</param>
    /// <param name="matrix">提供指标名称、列尺寸和标题样式的原矩阵。</param>
    /// <param name="token">构造各行和动态列时响应取消。</param>
    private static void InterleaveColumns(TableLayoutContent[] tables, MatrixObject matrix, CancellationToken token)
    {
        var result = tables[0];
        int left = result.HeaderColumnCount, top = result.HeaderRowCount;
        int columns = result.MatrixColumnSizes.Count;
        int dataCount = columns - left;
        if (dataCount == 0) return;

        // 原有角区可以横跨数列或纵跨若干标题层，按已定位坐标识别边界，不能按物理单元格序号猜测。
        var positions = TableLayoutPositioner.PlaceCells(result, columns, token);
        for (int row = 0; row < top; row++)
        {
            foreach (var (cell, column) in positions[row])
            {
                token.ThrowIfCancellationRequested();
                if (column >= left) cell.ColumnSpan *= tables.Length;
                else if (row + cell.RowSpan == top) cell.RowSpan++;
            }
        }
        for (int row = top; row < result.Rows.Count; row++)
        {
            token.ThrowIfCancellationRequested();
            var original = result.Rows[row].Cells;
            int headerCount = original.Count - dataCount;
            var expanded = original.Take(headerCount).ToList();
            for (int i = 0; i < dataCount; i++)
            {
                token.ThrowIfCancellationRequested();
                expanded.Add(original[headerCount + i]);
                for (int metric = 1; metric < tables.Length; metric++)
                    expanded.Add(tables[metric].Rows[row].Cells[left + i]);
            }
            result.Rows[row].Cells = expanded;
        }

        List<TableLayoutCell> headings = [];
        var widths = result.ColumnWidths.Take(left).ToList();
        var sizes = result.MatrixColumnSizes.Take(left).ToList();
        var style = matrix.Appearance?.Headers.LastOrDefault();
        for (int column = left; column < columns; column++)
        {
            token.ThrowIfCancellationRequested();
            bool total = matrix.ShowRowTotals && column == columns - 1;
            foreach (var measure in matrix.RowMeasures)
            {
                var heading = CreateCell(measure.Title);
                var role = measure.Appearance?.Headers.FirstOrDefault() ?? style;
                MatrixAppearanceResolver.Apply(heading, total ? role?.Total : role?.Detail);
                headings.Add(heading);
                var size = (total ? measure.TotalColumn : measure.DetailColumn) ?? result.MatrixColumnSizes[column];
                sizes.Add(size);
                if (result.ColumnWidths.Count > 0)
                    widths.Add(MatrixColumnWidthResolver.Resolve(size, result.ColumnWidths[column], matrix.DataColumnMinWidth));
            }
        }
        result.Rows.Insert(top, MatrixAppearanceResolver.CreateRow(headings, matrix.RowMeasures[0].Appearance?.Headers.FirstOrDefault() ?? style, 0));
        result.HeaderRowCount++;
        result.ColumnWidths = widths;
        result.MatrixColumnSizes = sizes;
    }

    /// <summary>在最终物理网格前插入可重复的静态标题行。跨列范围包括动态展开后的全部数值列和合计列。</summary>
    /// <param name="result">已完成标题合并和指标排列，尚未自动测量或切片的网格。</param>
    /// <param name="matrix">提供静态标题正文、字号和行高等样式的矩阵。</param>
    private static void AddMatrixTitle(TableLayoutContent result, MatrixObject matrix)
    {
        int left = result.HeaderColumnCount;
        int count = result.MatrixColumnSizes.Count - left;
        if (count == 0) return;
        var appearance = matrix.Appearance?.Title;
        var labels = Enumerable.Range(0, left)
            .Select(i => CreateCell(appearance?.RowHeaders.ElementAtOrDefault(i)?.Text ?? string.Empty)).ToList();
        var title = CreateCell(matrix.Title!);
        title.ColumnSpan = count;
        MatrixAppearanceResolver.Apply(title, appearance?.Detail);
        labels.Add(title);
        result.Rows.Insert(0, MatrixAppearanceResolver.CreateRow(labels, appearance, left));
        result.HeaderRowCount++;
    }
}

using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>完整Matrix合并后、分页前的两遍自动尺寸；只测已求值文字，不重新读取数据或修改角色模板。</summary>
internal static class MatrixAutoSizeResolver
{
    /// <summary>先计算未合并格，再把合并格的不足量补到最后一列/行，宽度受角色及全局限制。</summary>
    internal static void Apply(TableLayoutContent table, LayoutComponent component, MatrixObject matrix, ReportLayoutOptions options)
    {
        int count = table.MatrixColumnSizes.Count;
        if (count == 0 || table.Rows.Count == 0) return;
        var positions = TableLayoutPositioner.PlaceCells(table, count, options.RuntimeCancellationToken);
        // 显式角色列宽是物理尺寸；不能按更大的设计占位矩形再次缩放固定列。
        double[] widths = table.ColumnWidths.Count == count ? table.ColumnWidths.ToArray() : table.ResolveColumnWidths(component.Bounds.Width).ToArray();
        bool[] automatic = table.MatrixColumnSizes.Select(size => size?.AutoSize ?? matrix.AutoSize).ToArray();
        for (int column = 0; column < count; column++) if (automatic[column]) widths[column] = 0;
        foreach (var row in positions)
            foreach (var (cell, column) in row)
                if (automatic[column] && cell.ColumnSpan <= 1) widths[column] = Math.Max(widths[column], RequiredWidth(cell, component, options));
        for (int column = 0; column < count; column++) if (automatic[column]) widths[column] = ClampWidth(widths[column], column, table, matrix);
        foreach (var row in positions)
            foreach (var (cell, column) in row)
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (cell.ColumnSpan <= 1) continue;
                int last = column + cell.ColumnSpan - 1;
                if (!automatic[last]) continue;
                double deficit = RequiredWidth(cell, component, options) - widths.Skip(column).Take(cell.ColumnSpan).Sum();
                if (deficit > 0) widths[last] = ClampWidth(widths[last] + deficit, last, table, matrix);
            }
        table.ColumnWidths = widths.ToList();
        for (int row = 0; row < positions.Count; row++)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            var definition = table.Rows[row].MatrixAppearance;
            if (!(definition?.AutoSize ?? matrix.AutoSize)) continue;
            double height = .1;
            foreach (var (cell, column) in positions[row])
                if (cell.RowSpan <= 1) height = Math.Max(height, RequiredHeight(cell, column, widths, component, options));
            table.Rows[row].Height = MatrixRowHeightResolver.Resolve(height, definition);
        }
        for (int row = 0; row < positions.Count; row++)
            foreach (var (cell, column) in positions[row])
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (cell.RowSpan <= 1) continue;
                var last = table.Rows[row + cell.RowSpan - 1];
                if (!(last.MatrixAppearance?.AutoSize ?? matrix.AutoSize)) continue;
                double deficit = RequiredHeight(cell, column, widths, component, options) - table.Rows.Skip(row).Take(cell.RowSpan).Sum(item => item.Height);
                if (deficit > 0) last.Height = MatrixRowHeightResolver.Resolve(last.Height + deficit, last.MatrixAppearance);
            }
        double widthTotal = widths.Sum(), heightTotal = table.Rows.Sum(row => row.Height);
        if (!double.IsFinite(widthTotal) || !double.IsFinite(heightTotal)) throw new ReportLayoutException("Matrix自动尺寸总和超出有限数值范围。");
        component.Bounds = component.Bounds with { Width = widthTotal, Height = heightTotal };
    }

    /// <summary>最长显式行加四边配置的水平留白；未指定时保留旧一毫米总留白。</summary>
    private static double RequiredWidth(TableLayoutCell cell, LayoutComponent component, ReportLayoutOptions options)
    {
        return TableCellTextMeasurement.RequiredWidth(cell, component, options);
    }

    /// <summary>扣除水平留白后折行，逐行累加实际字体回退包络再加垂直留白；旧测量器仍保留一次主字体指标回调。</summary>
    private static double RequiredHeight(TableLayoutCell cell, int column, double[] widths, LayoutComponent component, ReportLayoutOptions options)
    {
        return TableCellTextMeasurement.RequiredHeight(cell, widths.Skip(column).Take(Math.Max(1, cell.ColumnSpan)).Sum(), component, options);
    }

    /// <summary>按运行列角色应用上下限，不能把最大值当成必须填满的宽度。</summary>
    private static double ClampWidth(double value, int column, TableLayoutContent table, MatrixObject matrix)
    {
        var size = table.MatrixColumnSizes[column];
        double lower = Math.Max(.1, Math.Max(size?.MinWidth ?? 0, column < table.HeaderColumnCount ? matrix.RowHeaderMinWidth : matrix.DataColumnMinWidth));
        double upper = size?.MaxWidth > 0 ? size.MaxWidth : double.PositiveInfinity;
        if (upper < lower) throw new ReportLayoutException("Matrix自动列最大宽度小于有效最小宽度。");
        return Math.Clamp(value, lower, upper);
    }

}

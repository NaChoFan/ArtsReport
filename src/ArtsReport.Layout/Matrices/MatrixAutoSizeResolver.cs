using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>完整Matrix合并后、分页前的两遍自动尺寸；只测已求值文字，不重新读取数据或修改角色模板。</summary>
internal static class MatrixAutoSizeResolver
{
    /// <summary>先计算未合并格，再从合并区域末端向前分配不足量。保留手工尺寸及各角色和全局的上限。</summary>
    internal static void Apply(TableLayoutContent table, LayoutComponent component, MatrixObject matrix, ReportLayoutOptions options)
    {
        int count = table.MatrixColumnSizes.Count;
        if (count == 0 || table.Rows.Count == 0) return;
        var positions = TableLayoutPositioner.PlaceCells(table, count, options.RuntimeCancellationToken);
        // 显式角色列宽是物理尺寸；不能按更大的设计占位矩形再次缩放固定列。
        double[] widths = table.ColumnWidths.Count == count ? table.ColumnWidths.ToArray() : table.ResolveColumnWidths(component.Bounds.Width).ToArray();
        bool[] automatic = table.MatrixColumnSizes.Select(size => size?.AutoSize ?? matrix.AutoSize).ToArray();
        // 旧模板仅用根开关或混合角色时继续只在最后一行、列补差。显式全自动网格才允许向前分配。
        bool distribute = matrix.AutoSize && table.MatrixColumnSizes.All(size => size?.AutoSize == true)
            && table.Rows.All(item => item.MatrixAppearance?.AutoSize == true);
        // 原生简单矩阵先按带外伸留量的整串宽度定列，再用同一字体规则冻结可见行。
        // 只按字形前进量定列会让浏览器在姓名中间换行，后续行超出既定表高而被裁掉。
        table.MeasureFittedCells = matrix is { AutoSize: true, UseNativeCorner: true }
            && (matrix.Advanced is null || !string.IsNullOrWhiteSpace(matrix.Advanced.SecondaryExpression))
            && options.TextMeasurer is IReportFontMetricsProvider
            && table.MatrixColumnSizes.Any(size => size?.AutoSize == true);
        // 折叠箭头在预览中使用行内字符，原生则占用左侧留白。按同一次字体整形后的整串宽差抵扣，
        // 保留按字距计算的留量，且不把外伸留量重复算在箭头上。标题格已与设计原型隔离。
        if (table.MatrixOtherHeader is { } other && other.Cell.Padding is { } inset)
        {
            var style = TableCellStyleResolver.Resolve(component, other.Cell);
            double Width(string text)
            {
                double advance = ReportTextMeasurement.MeasureWidth(text, style, options);
                return table.MeasureFittedCells ? LegacyTextMetrics.MeasureAutoWidth(advance, style) : advance;
            }
            inset.Left = Math.Max(0, inset.Left - Math.Max(0, Width(other.Cell.Text) - Width(other.Caption)));
            table.MatrixOtherHeader = null;
        }
        // 原型为展开控件留出的缩进已经包含按钮宽度。预览用行内箭头时不再把它重复加到文字之前。
        if (matrix.Advanced?.AllowRowCollapse == true && matrix.SteppedRows)
            foreach (var row in table.Rows)
            {
                if (row.MatrixSubtotalLevel != 0 || row.Cells.FirstOrDefault() is not { PreviewTableCommand: not null, Padding: { } indent } title
                    || !(title.Text.StartsWith("▸ ", StringComparison.Ordinal) || title.Text.StartsWith("▾ ", StringComparison.Ordinal))) continue;
                var padding = indent.Clone();
                padding.Left = Math.Max(0, padding.Left - ReportTextMeasurement.MeasureWidth(title.Text[..2],
                    TableCellStyleResolver.Resolve(component, title), options));
                title.Padding = padding;
            }
        // 自动行原型保留了设计端的亚像素行距。只取同一网格的自动总计做单行参考，实际是否吻合在字体测量后判断。
        if (table.MeasureFittedCells && matrix.Appearance?.Total is { AutoSize: true, Height: > 0 } total)
            table.NativeSingleLineHeight = total.Height;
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
                // 末列达到上限后，较早的自动列仍能容纳剩余标题，避免多级标题被迫折行或截断。
                for (int i = last; i >= (distribute ? column : last) && deficit > 0; i--)
                {
                    options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    if (!automatic[i]) continue;
                    double previous = widths[i];
                    widths[i] = ClampWidth(previous + deficit, i, table, matrix);
                    deficit -= widths[i] - previous;
                }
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
                int lastRow = row + cell.RowSpan - 1;
                for (int i = lastRow; i >= (distribute ? row : lastRow) && deficit > 0; i--)
                {
                    options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    var candidate = table.Rows[i];
                    if (!(candidate.MatrixAppearance?.AutoSize ?? matrix.AutoSize)) continue;
                    double previous = candidate.Height;
                    candidate.Height = MatrixRowHeightResolver.Resolve(previous + deficit, candidate.MatrixAppearance);
                    deficit -= candidate.Height - previous;
                }
            }
        double widthTotal = widths.Sum(), heightTotal = table.Rows.Sum(row => row.Height);
        if (!double.IsFinite(widthTotal) || !double.IsFinite(heightTotal)) throw new ReportLayoutException("Matrix自动尺寸总和超出有限数值范围。");
        component.Bounds = component.Bounds with { Width = widthTotal, Height = heightTotal };
        MatrixGlassFill.Apply(table, widthTotal, options.RuntimeCancellationToken);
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

using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>普通表格在行高计算前解析自动列宽与跨列补差，不把运行尺寸写回源模板。</summary>
internal static class TableAutoColumnWidthResolver
{
    /// <summary>先未跨列格，再将合并宽度不足补到末尾自动列；显式固定列不因框宽过期而被同比拉伸。</summary>
    internal static void Apply(TableObject source, LayoutComponent component, ReportLayoutOptions options)
    {
        bool automatic = source.Columns.Any(column => column.AutoSize);
        if ((!automatic && source.Columns.All(column => column.MinWidth == 0 && column.MaxWidth is null))
            || component.Content is not TableLayoutContent table) return;
        double[] widths = table.ResolveColumnWidths(component.Bounds.Width).ToArray();
        bool constrained = false;
        for (int column = 0; column < widths.Length; column++)
        {
            var definition = source.Columns.ElementAtOrDefault(column);
            if (definition is not null && !double.IsFinite(definition.Width)) throw new ReportLayoutException("设计列宽必须为有限毫米值。");
            double original = widths[column];
            if (automatic && definition?.Width > 0) widths[column] = definition.Width;
            widths[column] = Clamp(widths[column], definition); constrained |= widths[column] != original;
        }
        if (automatic)
        {
            var positions = TableLayoutPositioner.PlaceCells(table, widths.Length, options.RuntimeCancellationToken);
            double?[] required = new double?[widths.Length];
            foreach (var row in positions)
                foreach (var (cell, column) in row)
                {
                    options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    if (cell.ColumnSpan <= 1 && source.Columns.ElementAtOrDefault(column)?.AutoSize == true)
                        required[column] = Math.Max(required[column] ?? 0, TableCellTextMeasurement.RequiredWidth(cell, component, options));
                }
            for (int column = 0; column < widths.Length; column++)
                if (required[column] is { } value) widths[column] = Clamp(value, source.Columns.ElementAtOrDefault(column));
            foreach (var row in positions)
                foreach (var (cell, column) in row)
                {
                    options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    int count = Math.Max(1, cell.ColumnSpan), last = column + count - 1;
                    if (count <= 1 || source.Columns.ElementAtOrDefault(last)?.AutoSize != true) continue;
                    double deficit = TableCellTextMeasurement.RequiredWidth(cell, component, options) - widths.Skip(column).Take(count).Sum();
                    if (deficit > 0) widths[last] = Clamp(widths[last] + deficit, source.Columns[last]);
                }
        }
        if (!automatic && !constrained) return;
        double total = widths.Sum();
        if (!double.IsFinite(total)) throw new ReportLayoutException("表格自动列宽总和超出有限数值范围。");
        table.ColumnWidths = widths.ToList(); table.PreserveColumnWidths = true;
        component.Bounds = component.Bounds with { Width = total };
    }

    /// <summary>空上限不限制，明确零保持零；无效范围不能退化为缺省均分。</summary>
    private static double Clamp(double width, TableColumn? column)
    {
        double minimum = column?.MinWidth ?? 0, maximum = column?.MaxWidth ?? double.PositiveInfinity;
        if (!double.IsFinite(width) || width < 0 || !double.IsFinite(minimum) || minimum < 0
            || (column?.MaxWidth is { } value && (!double.IsFinite(value) || value < minimum)))
            throw new ReportLayoutException("表格列宽及下限必须为非负有限毫米值，最大列宽不能小于最小列宽。");
        return Math.Clamp(width, minimum, maximum);
    }
}

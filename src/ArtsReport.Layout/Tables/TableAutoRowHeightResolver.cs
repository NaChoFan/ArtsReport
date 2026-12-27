using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>普通表格分页前的行尺寸解析；先非跨行格，再向跨行区域最后一个自动行补差。</summary>
internal static class TableAutoRowHeightResolver
{
    /// <summary>只更新布局快照，固定行不按内容变化；最大值截断后不擅自扩大其他行。</summary>
    internal static void Apply(TableObject source, LayoutComponent component, ReportLayoutOptions options)
    {
        if (component.Content is not TableLayoutContent table || source.Rows.Count == 0) return;
        bool automatic = source.Rows.Any(row => row.AutoSize);
        if (!automatic && source.Rows.All(row => row.MinHeight == 0 && row.MaxHeight is null)) return;
        bool constrained = false;
        for (int row = 0; row < source.Rows.Count; row++)
        {
            double height = Clamp(table.Rows[row].Height, source.Rows[row]);
            constrained |= height != table.Rows[row].Height; table.Rows[row].Height = height;
        }
        if (automatic)
        {
            double[] widths = table.ResolveColumnWidths(component.Bounds.Width).ToArray();
            double Measure(TableLayoutCell cell, int column) => TableCellTextMeasurement.RequiredHeight(cell,
                widths.Skip(column).Take(Math.Max(1, cell.ColumnSpan)).Sum(), component, options);
            var positions = TableLayoutPositioner.PlaceCells(table, widths.Length, options.RuntimeCancellationToken);
            for (int row = 0; row < positions.Count; row++)
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (!source.Rows[row].AutoSize) continue;
                double? required = null;
                foreach (var (cell, column) in positions[row])
                    if (cell.RowSpan <= 1) required = Math.Max(required ?? 0, Measure(cell, column));
                // 只有跨行格/空行时保留设计高度，不能把整行无依据地降为零。
                if (required is not null) table.Rows[row].Height = Clamp(required.Value, source.Rows[row]);
            }
            for (int row = 0; row < positions.Count; row++)
                foreach (var (cell, column) in positions[row])
                {
                    options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    int count = Math.Max(1, cell.RowSpan), last = row + count - 1;
                    if (count <= 1 || !source.Rows[last].AutoSize) continue;
                    double deficit = Measure(cell, column) - table.Rows.Skip(row).Take(count).Sum(item => item.Height);
                    if (deficit > 0) table.Rows[last].Height = Clamp(table.Rows[last].Height + deficit, source.Rows[last]);
                }
        }
        double total = table.Rows.Sum(row => row.Height);
        if (!double.IsFinite(total)) throw new ReportLayoutException("表格自动行高总和超出有限数值范围。");
        component.Bounds = component.Bounds with { Height = automatic || constrained ? total : Math.Max(component.Bounds.Height, total) };
    }

    /// <summary>零最大值是真正的上限；null不限，与FRX的默认1000px严格区分。</summary>
    private static double Clamp(double height, TableRow row)
    {
        double maximum = row.MaxHeight ?? double.PositiveInfinity;
        if (!double.IsFinite(height) || height < 0 || !double.IsFinite(row.MinHeight) || row.MinHeight < 0
            || (row.MaxHeight is { } value && (!double.IsFinite(value) || value < 0)) || maximum < row.MinHeight)
            throw new ReportLayoutException("表格行高与上下限必须为非负有限毫米值，且最大行高不能小于最小行高。");
        return Math.Clamp(height, row.MinHeight, maximum);
    }
}

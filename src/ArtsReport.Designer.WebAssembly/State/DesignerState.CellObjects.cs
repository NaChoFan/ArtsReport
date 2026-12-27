using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private ReportComponent? _selectedCellObject;

    /// <summary>解析设计器使用的毫米列宽，旧模板缺失部分使用已知列平均值。</summary>
    internal static IReadOnlyList<double> GetTableColumnWidths(TableObject table)
    {
        int columnCount = Math.Max(table.Columns.Count, table.Rows.Select(row => row.Cells.Sum(cell => Math.Max(1, cell.ColumnSpan))).DefaultIfEmpty(0).Max());
        if (columnCount == 0) return [];
        double fallback = table.Columns.Where(column => column.Width > 0 && double.IsFinite(column.Width)).Select(column => column.Width).DefaultIfEmpty(1).Average();
        double[] widths = Enumerable.Range(0, columnCount)
            .Select(index => index < table.Columns.Count && table.Columns[index].Width > 0 && double.IsFinite(table.Columns[index].Width) ? table.Columns[index].Width : fallback)
            .ToArray();
        double total = widths.Sum();
        double target = table.Width > 0 ? table.Width : total;
        return widths.Select(width => width / total * target).ToArray();
    }

    /// <summary>表格仍为页面选择，子对象只在所属的当前单元格内有效。</summary>
    internal ReportComponent? SelectedCellObject => _selectedCellObject is { } child
        && SelectedTableCell?.Components.Contains(child) == true ? child : null;

    /// <summary>从画布或单元格对象列表选择子项。先校验归属，再一次性刷新选择。</summary>
    internal void SelectCellObject(TableObject table, TableCell cell, ReportComponent? child)
    {
        if (!ContainsRuntimeComponent(Report, table) || !table.Rows.Any(row => row.Cells.Contains(cell))
            || child is not null && !cell.Components.Contains(child)) return;
        UpdateComponentSelection(table, false);
        _selectedTableCell = _selectedTableCellAnchor = cell;
        _selectedCellObject = child;
        NotifyChanged();
    }

    /// <summary>按合并区域的实际大小放置普通文本或复选框，保留单元格自身的正文和表达式。</summary>
    internal void InsertCellObject(TableObject table, TableCell cell, DesignerToolKind kind)
    {
        if (kind is not (DesignerToolKind.Text or DesignerToolKind.CheckBox)
            || !CanApplyConditionDraft(Report, table, cell) || SelectedTableCells.Count != 1) return;
        var (width, height) = GetCellObjectArea(table, cell);
        double side = Math.Min(5, Math.Min(width, height));
        ReportComponent child = kind == DesignerToolKind.CheckBox
            ? new CheckBoxObject { Text = "", Width = side, Height = side }
            : new TextObject { Text = "文本", Width = Math.Min(20, width), Height = Math.Min(6, height) };
        child.Name = CreateComponentName(kind == DesignerToolKind.CheckBox ? "CellCheckBox" : "CellText");
        // 新增对象优先水平排列，其次换至下方。小格即使重叠，属性栏仍能逐一选择和调整。
        double after = cell.Components.Select(item => item.Left + item.Width + 1).DefaultIfEmpty().Max();
        if (after + child.Width <= width) child.Left = Math.Max(0, after);
        else child.Top = Math.Clamp(cell.Components.Select(item => item.Top + item.Height + 1).DefaultIfEmpty().Max(), 0, height - child.Height);
        UpdateTableCell(table, cell, target =>
        {
            target.Components.Add(child);
            _selectedCellObject = child;
        });
    }

    private static (double Width, double Height) GetCellObjectArea(TableObject table, TableCell cell)
    {
        var placement = BuildTableCellPlacements(table).Single(item => item.Cell == cell);
        double width = GetTableColumnWidths(table).Skip(placement.Column).Take(placement.ColumnSpan).Sum();
        double height = table.Rows.Skip(placement.Row).Take(placement.RowSpan).Sum(row => row.Height);
        return (Math.Max(1, width), Math.Max(1, height));
    }

    /// <summary>仅修改仍选中的真实对象，阻断旧属性面板在撤销、换格或切换文档后的迟到回调。</summary>
    internal void EditCellObject(ReportComponent child, Action edit)
    {
        if (SelectedComponent is not TableObject table || SelectedTableCell is not { } cell
            || SelectedCellObject != child || !CanApplyConditionDraft(Report, table, cell)) return;
        UpdateTableCell(table, cell, _ => edit());
    }

    /// <summary>删除子项后停留在所属单元格，不影响正文或同级对象。</summary>
    internal void RemoveCellObject(ReportComponent child)
    {
        if (child.IsLocked || SelectedTableCell is not { } cell) return;
        EditCellObject(child, () =>
        {
            cell.Components.Remove(child);
            _selectedCellObject = null;
        });
    }
}

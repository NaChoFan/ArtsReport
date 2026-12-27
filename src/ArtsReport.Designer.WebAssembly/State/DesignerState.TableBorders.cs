using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>为选中的逻辑单元格统一设置线型，逐边设置仍然优先，按一次操作撤销。</summary>
    /// <param name="style">标准线型或空值。未指定图案的自定义样式不接受新建。</param>
    internal void SetSelectedCellBorderStyle(ReportBorderStyle? style)
    {
        if (SelectedComponent is not TableObject { IsLocked: false } || SelectedTableCell is null
            || style is { } value && (!Enum.IsDefined(value) || value == ReportBorderStyle.Custom)) return;
        UpdateSelectedTableCells(item => item.BorderStyle = style);
    }

    /// <summary>更改某一边线型，保留该边已有的颜色和宽度。恢复继承时清除空的覆盖项。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="cell">目标单元格。</param>
    /// <param name="edge">正在编辑的单一边。</param>
    /// <param name="style">要覆盖的样式，空值恢复继承。</param>
    internal void SetCellSideStyle(TableObject table, TableCell cell, ReportBorderLines edge, ReportBorderStyle? style)
    {
        if (table.IsLocked || style == ReportBorderStyle.Custom) return;
        var side = cell.BorderSides?.GetSide(edge)?.Clone() ?? new();
        side.Style = style;
        UpdateTableCellBorderSide(table, cell, edge, side);
    }

    /// <summary>提交单格某一边覆盖；空值清除该边覆盖，验证失败不产生撤销或部分修改。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="cell">目标单元格。</param>
    /// <param name="line">单一边线。</param>
    /// <param name="value">覆盖值或null。</param>
    public void UpdateTableCellBorderSide(TableObject table, TableCell cell, ReportBorderLines line, ReportBorderSide? value)
    {
        ArgumentNullException.ThrowIfNull(table); ArgumentNullException.ThrowIfNull(cell);
        if (line is not (ReportBorderLines.Left or ReportBorderLines.Top or ReportBorderLines.Right or ReportBorderLines.Bottom)) { SetError("必须指定单一边线。"); return; }
        if (value?.GetValidationError() is string error) { SetError(error); return; }
        if (value is { Style: null, Width: null, Color: null }) value = null;
        ReportBorderSides sides = cell.BorderSides?.Clone() ?? new();
        switch (line)
        {
            case ReportBorderLines.Left: sides.Left = value?.Clone(); break;
            case ReportBorderLines.Top: sides.Top = value?.Clone(); break;
            case ReportBorderLines.Right: sides.Right = value?.Clone(); break;
            case ReportBorderLines.Bottom: sides.Bottom = value?.Clone(); break;
        }
        UpdateTableCell(table, cell, item => item.BorderSides = sides is { Left: null, Top: null, Right: null, Bottom: null } ? null : sides);
    }
}

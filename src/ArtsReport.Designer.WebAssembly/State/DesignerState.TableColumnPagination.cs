using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>在单次撤销事务中更新逻辑列分页；补齐旧模板缺列但不缩放设计宽度，非法输入不产生快照。</summary>
    /// <param name="table">拥有此逻辑列的表格。</param>
    /// <param name="columnIndex">零基逻辑列号。</param>
    /// <param name="pageBreak">是否在本列之前产生新面板。</param>
    /// <param name="keepColumns">包含本列的连续保留数量，0或1不成组。</param>
    public void UpdateTableColumnPagination(TableObject table, int columnIndex, bool pageBreak, int keepColumns)
    {
        ArgumentNullException.ThrowIfNull(table);
        int count = GetTableColumnCount(table);
        if (columnIndex < 0 || columnIndex >= count) { SetError("目标逻辑列不存在。"); return; }
        if (keepColumns < 0 || keepColumns > count - columnIndex)
        {
            SetError("连续保留列数必须为非负整数且不能超出剩余逻辑列数（包含当前列）。"); return;
        }
        TableColumn? previous = table.Columns.ElementAtOrDefault(columnIndex);
        if ((previous?.PageBreak ?? false) == pageBreak && (previous?.KeepColumns ?? 0) == keepColumns) return;
        CaptureEditSnapshot(); EnsureTableColumns(table, count, false);
        table.Columns[columnIndex].PageBreak = pageBreak; table.Columns[columnIndex].KeepColumns = keepColumns; MarkChanged();
    }
}

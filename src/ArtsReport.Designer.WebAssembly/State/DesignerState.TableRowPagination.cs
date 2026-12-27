using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>在单个撤销事务中更新行分页意图；无变化或非法数量不产生快照，源声明不按运行组覆盖。</summary>
    /// <param name="table">拥有此行的表格。</param>
    /// <param name="row">目标行。</param>
    /// <param name="pageBreak">是否在此行之前换页。</param>
    /// <param name="keepRows">包含此行的连续保留数量，0或1不成组。</param>
    public void UpdateTableRowPagination(TableObject table, TableRow row, bool pageBreak, int keepRows)
    {
        ArgumentNullException.ThrowIfNull(table); ArgumentNullException.ThrowIfNull(row);
        int index = table.Rows.IndexOf(row);
        if (index < 0) { SetError("目标行不属于当前表格。"); return; }
        if (keepRows < 0 || keepRows > table.Rows.Count - index)
        {
            SetError("连续保留行数必须为非负整数且不能超出剩余行数（包含当前行）。"); return;
        }
        if (row.PageBreak == pageBreak && row.KeepRows == keepRows) return;
        CaptureEditSnapshot(); row.PageBreak = pageBreak; row.KeepRows = keepRows; MarkChanged();
    }
}

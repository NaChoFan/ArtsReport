using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>只接纳观察器给出的实际Table/源格配对；不按显示文字、名称、合并跨度或分页克隆猜测位置。</summary>
    private void ObservePreparationTableFailure(ReportDocument owner, TableObject table, TableCell cell,
        (string? Property, int? Ordinal, int? Character) detail)
    {
        string? cellPath = null;
        for (int row = 0; row < table.Rows.Count; row++)
        for (int column = 0; column < table.Rows[row].Cells.Count; column++)
        {
            if (!ReferenceEquals(table.Rows[row].Cells[column], cell)) continue;
            if (cellPath is not null) return; // 同一格引用出现在多个位置，不能由该通知确定唯一物理源格。
            cellPath = $"Rows/{row}/Cells/{column}";
        }
        if (cellPath is null) return;
        string property = detail.Property is null ? cellPath : cellPath + "/" + detail.Property;
        ObservePreparationFailure(owner, table, (property, detail.Ordinal, detail.Character));
    }
}

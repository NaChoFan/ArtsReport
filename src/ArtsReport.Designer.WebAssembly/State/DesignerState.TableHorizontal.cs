using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>顶层横向分页表使用逻辑宽画布；容器内横向组合尚未支持，不因此放开所有组件的物理边界。</summary>
    private static bool SupportsHorizontalDesignOverflow(ReportComponent component, ContainerObject? owner)
        => owner is null && component is TableObject { HorizontalPagination: true };

    /// <summary>在单次撤销中更新宽表切列开关、固定重复列和二维页序；校验失败不写快照。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="enabled">是否在超宽时横向分页。</param>
    /// <param name="fixedColumns">非负固定列数，运行时按逻辑列数钳制，声明不修改。</param>
    /// <param name="order">先右后下或先下后右。</param>
    public void UpdateTableHorizontalPagination(TableObject table, bool enabled, int fixedColumns, ReportTablePageOrder order)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (fixedColumns < 0 || !Enum.IsDefined(order)) { SetError("固定重复列数必须为非负整数，分页顺序必须有效。"); return; }
        if (enabled && order == ReportTablePageOrder.Wrapped) { SetError("Wrapped同页绕排尚未实现，请选择先右后下或先下后右。"); return; }
        if (table.HorizontalPagination == enabled && table.HeaderColumnCount == fixedColumns && table.PageOrder == order) return;
        CaptureEditSnapshot(); table.HorizontalPagination = enabled; table.HeaderColumnCount = fixedColumns; table.PageOrder = order; MarkChanged();
    }
}

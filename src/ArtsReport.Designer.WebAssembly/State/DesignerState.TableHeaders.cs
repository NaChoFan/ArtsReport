using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>单事务修改表格自动纵向分页，不改合并格切片意图；关闭后显式行换页仍执行。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="enabled">是否按纸面高度自动分页。</param>
    public void UpdateTableVerticalPagination(TableObject table, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.VerticalPagination == enabled) return;
        CaptureEditSnapshot(); table.VerticalPagination = enabled; MarkChanged();
    }

    /// <summary>在单个撤销事务中修改原生独立轴标题重复开关，不隐式修改总开关或固定行列数。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="rowHeaders">是否在横向续页重复固定列。</param>
    /// <param name="columnHeaders">是否在纵向续页重复固定行。</param>
    public void UpdateTableAxisRepeat(TableObject table, bool rowHeaders, bool columnHeaders)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.RepeatRowHeaders == rowHeaders && table.RepeatColumnHeaders == columnHeaders) return;
        CaptureEditSnapshot();
        table.RepeatRowHeaders = rowHeaders; table.RepeatColumnHeaders = columnHeaders;
        MarkChanged();
    }

    /// <summary>在一个撤销事务中修改固定行数和重复开关；null恢复历史单行行为，非法值不产生快照。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="count">声明行数，非负整数或null。</param>
    /// <param name="repeat">是否在续页重复有效表头。</param>
    public void UpdateTableHeaders(TableObject table, int? count, bool repeat)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (count < 0) { SetError("固定表头行数必须为非负整数，留空兼容旧单行配置。"); return; }
        if (table.HeaderRowCount == count && table.RepeatHeader == repeat) return;
        CaptureEditSnapshot(); table.HeaderRowCount = count; table.RepeatHeader = repeat; MarkChanged();
    }
}

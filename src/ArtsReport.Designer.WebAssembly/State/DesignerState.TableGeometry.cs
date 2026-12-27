using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>设置指定逻辑列的运行尺寸策略；旧模板缺失列定义时在同一撤销事务中补齐，不改设计宽度。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="columnIndex">零基逻辑列号。</param>
    /// <param name="sizing">只读取AutoSize/MinWidth/MaxWidth，不使用Name/Width。</param>
    public void UpdateTableColumnSizing(TableObject table, int columnIndex, TableColumn sizing)
    {
        ArgumentNullException.ThrowIfNull(table); ArgumentNullException.ThrowIfNull(sizing);
        if (columnIndex < 0 || columnIndex >= GetTableColumnCount(table)) return;
        if (!double.IsFinite(sizing.MinWidth) || sizing.MinWidth < 0
            || (sizing.MaxWidth is { } value && (!double.IsFinite(value) || value < sizing.MinWidth)))
        {
            SetError("列宽上下限必须为非负有限毫米值，最大值不能小于最小值；留空最大值表示不限。"); return;
        }
        CaptureEditSnapshot(); EnsureTableColumns(table, GetTableColumnCount(table));
        TableColumn column = table.Columns[columnIndex]; column.AutoSize = sizing.AutoSize;
        column.MinWidth = sizing.MinWidth; column.MaxWidth = sizing.MaxWidth; MarkChanged();
    }

    /// <summary>设置行自动尺寸与运行上下限，创建单次撤销；不把预览测量结果写回设计行高。</summary>
    /// <param name="row">目标行。</param>
    /// <param name="automatic">是否启用内容测量。</param>
    /// <param name="minimum">最小毫米高度。</param>
    /// <param name="maximum">最大毫米高度，null不限制，0是零上限。</param>
    public void UpdateTableRowSizing(TableRow row, bool automatic, double minimum, double? maximum)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!double.IsFinite(minimum) || minimum < 0 || (maximum is { } value && (!double.IsFinite(value) || value < minimum)))
        {
            SetError("行高上下限必须为非负有限毫米值，最大值不能小于最小值；留空最大值表示不限。"); return;
        }
        CaptureEditSnapshot(); row.AutoSize = automatic; row.MinHeight = minimum; row.MaxHeight = maximum; MarkChanged();
    }

    /// <summary>提交结构编辑前验证实际行高总和；先检查再捕获撤销，不允许失败留下半次编辑或无穷外框。</summary>
    private bool TryGetTableRowsHeight(IEnumerable<double> heights, out double total)
    {
        total = 0;
        foreach (double height in heights)
        {
            if (!double.IsFinite(height) || height < 0 || height > double.MaxValue - total)
            {
                SetError("表格行高必须为非负有限值，且总高度不能溢出；本次修改未应用。");
                return false;
            }
            total += height;
        }
        return true;
    }

    /// <summary>显式调整整表高度时按已有行高比例重分配，行高总和与外框一致；移动/仅改宽度不调用此入口。</summary>
    private static void RescaleTableRows(TableObject table, double targetHeight)
    {
        if (table.Rows.Count == 0 || !double.IsFinite(targetHeight) || targetHeight <= 0) return;
        double[] weights = table.Rows.Select(row => double.IsFinite(row.Height) ? Math.Max(0, row.Height) : 0).ToArray();
        double maximum = weights.Max();
        // 先归一化再求和，避免多个极大有限行高相加溢出；全零/非法权重在用户明确调整高度时均分。
        for (int index = 0; index < weights.Length; index++) weights[index] = maximum > 0 ? weights[index] / maximum : 1;
        double total = weights.Sum(); int lastPositive = Array.FindLastIndex(weights, value => value > 0); double assigned = 0;
        for (int index = 0; index < table.Rows.Count; index++)
        {
            double height = index == lastPositive ? Math.Max(0, targetHeight - assigned) : targetHeight * (weights[index] / total);
            table.Rows[index].Height = height; assigned += height;
        }
    }
}

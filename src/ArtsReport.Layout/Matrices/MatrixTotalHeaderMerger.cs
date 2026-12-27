using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>将总计角色中明确的标题ColSpan恢复到布局，不能跨入聚合列或吞掉非空覆盖标题。</summary>
internal static class MatrixTotalHeaderMerger
{
    /// <summary>条件求值后仅合并总计行的首个标题；数值坐标已计算完成，导出共用同一ColumnSpan。</summary>
    internal static void Apply(TableLayoutContent table, MatrixObject matrix, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var headers = matrix.Appearance?.Total?.RowHeaders;
        if (!matrix.ShowColumnTotals || table.Rows.Count <= table.HeaderRowCount) return;
        if (!matrix.UseNativeRowHeaders && (headers is null || headers.Count == 0)) return;
        int span = matrix.UseNativeRowHeaders ? table.HeaderColumnCount : headers![0].ColumnSpan;
        if (span <= 1) return;
        if (span > table.HeaderColumnCount || (!matrix.UseNativeRowHeaders && headers![0].RowSpan != 1))
            throw new ReportLayoutException("Matrix总计标题跨度只能覆盖行标题列，且不能跨行。");
        var total = table.Rows[^1];
        for (int index = 1; index < span; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prototype = headers?.ElementAtOrDefault(index);
            if (prototype is not null && (!string.IsNullOrEmpty(prototype.Text) || !string.IsNullOrEmpty(prototype.Expression) || prototype.ColumnSpan != 1 || prototype.RowSpan != 1))
                throw new ReportLayoutException("Matrix总计标题覆盖区域必须为空白占位，不能丢弃标题或另一合并锚点。");
            if (index >= total.Cells.Count || !string.IsNullOrEmpty(total.Cells[index].Text) || total.Cells[index].NumericValue is not null)
                throw new ReportLayoutException("Matrix总计标题覆盖区域包含数据，不能执行合并。");
        }
        total.Cells[0].ColumnSpan = span;
        total.Cells.RemoveRange(1, span - 1);
    }
}

namespace ArtsReport.Layout;

/// <summary>原生行标题树的内层汇总占据父路径右侧剩余标题列；必须在父标题覆盖格删除前执行。</summary>
internal static class MatrixNativeSubtotalHeaderMerger
{
    /// <summary>仅合并已生成的空标题占位，聚合列不参与；跨度由轴层数计算而非照抄模板RowSpan。</summary>
    internal static void Apply(TableLayoutContent table, CancellationToken cancellationToken)
    {
        foreach (var row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row.MatrixSubtotalLevel is not int level) continue;
            int anchor = level + 1;
            int span = table.HeaderColumnCount - anchor;
            if (span <= 1) continue;
            for (int index = anchor + 1; index < table.HeaderColumnCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!string.IsNullOrEmpty(row.Cells[index].Text) || row.Cells[index].NumericValue is not null)
                    throw new ReportLayoutException("Matrix原生汇总标题不能覆盖非空文字或数值。");
            }
            row.Cells[anchor].ColumnSpan = span;
            row.Cells.RemoveRange(anchor + 1, span - 1);
        }
    }
}

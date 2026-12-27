namespace ArtsReport.Layout;

/// <summary>在条件样式按完整逻辑坐标计算之后合并父级行头；只改变结构，不求值、不改变数值。</summary>
internal static class MatrixRowHeaderMerger
{
    /// <summary>按父路径Ordinal合并连续所属行；原生模式的汇总带父路径，普通汇总为空而中断。删除覆盖格供所有输出共用。</summary>
    internal static void Apply(TableLayoutContent table, CancellationToken cancellationToken)
    {
        HashSet<TableLayoutCell> covered = [];
        for (int level = 0; level < table.HeaderColumnCount - 1; level++)
        {
            int row = table.HeaderRowCount;
            while (row < table.Rows.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = table.Rows[row].MatrixRowHeaderPath;
                if (path is null || path.Count <= level) { row++; continue; }
                int end = row + 1;
                while (end < table.Rows.Count && SamePrefix(path, table.Rows[end].MatrixRowHeaderPath, level))
                { cancellationToken.ThrowIfCancellationRequested(); end++; }
                table.Rows[row].Cells[level].RowSpan = end - row;
                table.Rows[row].Cells[level].MatrixParentHeader = true;
                for (int index = row + 1; index < end; index++) covered.Add(table.Rows[index].Cells[level]);
                row = end;
            }
        }
        foreach (var row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            row.Cells.RemoveAll(covered.Contains);
        }
    }

    /// <summary>同名子层在不同父层下不能合并，文化排序也不能把不同业务路径视作相同。</summary>
    private static bool SamePrefix(IReadOnlyList<string> left, IReadOnlyList<string>? right, int level)
    {
        if (right is null || left.Count <= level || right.Count <= level) return false;
        for (int index = 0; index <= level; index++)
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal)) return false;
        return true;
    }
}

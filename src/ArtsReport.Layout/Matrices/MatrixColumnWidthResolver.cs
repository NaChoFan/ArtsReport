using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>把角色模板解析为最终物理列宽；后端导出和横向分页共同消费Table.ColumnWidths。</summary>
internal static class MatrixColumnWidthResolver
{
    /// <summary>手工角色模板未配置时不影响旧布局；配置时合并全局下限及逐列上下限，不允许互相矛盾。</summary>
    public static void Apply(TableLayoutContent table, MatrixObject matrix, int headerCount, IReadOnlyList<int> levels)
    {
        var definitions = matrix.ColumnSizes;
        table.MatrixColumnSizes = Enumerable.Range(0, headerCount).Select(index => definitions?.RowHeaders.ElementAtOrDefault(index))
            .Concat(levels.Select(level => level < 0 ? definitions?.Detail : definitions?.Subtotals.ElementAtOrDefault(level))).ToList();
        if (matrix.ShowRowTotals) table.MatrixColumnSizes.Add(definitions?.Total);
        if (matrix.ColumnSizes is not MatrixColumnSizeTemplate sizes) return;
        if (sizes.RowHeaders.Count != headerCount)
            throw new ReportLayoutException($"Matrix {matrix.Name} 的手工标题列数量与行维度不一致。");
        double fallback = matrix.Width / (headerCount + levels.Count + (matrix.ShowRowTotals ? 1 : 0));
        if (!double.IsFinite(fallback) || fallback <= 0) fallback = 1;
        List<double> result = sizes.RowHeaders.Select(size => Resolve(size, fallback, matrix.RowHeaderMinWidth)).ToList();
        foreach (int level in levels)
        {
            MatrixColumnSize? size = level < 0 ? sizes.Detail : sizes.Subtotals.ElementAtOrDefault(level);
            result.Add(Resolve(size, fallback, matrix.DataColumnMinWidth));
        }
        if (matrix.ShowRowTotals) result.Add(Resolve(sizes.Total, fallback, matrix.DataColumnMinWidth));
        if (!double.IsFinite(result.Sum())) throw new ReportLayoutException("Matrix手工列宽总和超出有限数值范围。");
        table.ColumnWidths = result;
    }

    /// <summary>逐列限制只在手工尺寸路径生效；零最大值表示不限，不把非法上下限静默交换。</summary>
    internal static double Resolve(MatrixColumnSize? size, double fallback, double minimum)
    {
        size ??= new();
        if (new[] { size.Width, size.MinWidth, size.MaxWidth }.Any(value => !double.IsFinite(value) || value < 0))
            throw new ReportLayoutException("Matrix手工列尺寸必须为非负有限毫米数值。");
        double lower = Math.Max(minimum, size.MinWidth), upper = size.MaxWidth > 0 ? size.MaxWidth : double.PositiveInfinity;
        if (upper < lower) throw new ReportLayoutException("Matrix列最大宽度小于有效最小宽度，请调整逐列限制或全局下限。");
        return Math.Clamp(size.Width > 0 ? size.Width : fallback, lower, upper);
    }
}

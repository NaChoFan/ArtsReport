using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>校验行指标定义。未配置行指标时使用一个空槽，继续走原有单值属性、格式和诊断路径。</summary>
    /// <param name="matrix">当前正在准备的矩阵。</param>
    /// <returns>按显示顺序冻结的本次指标引用，不修改模板。</returns>
    /// <exception cref="ReportLayoutException">指标名重复、缺少必要的表达式或聚合类型无效。</exception>
    private static MatrixMeasureDefinition?[] GetRowMeasures(MatrixObject matrix)
    {
        if (matrix.RowMeasures.Count == 0) return [null];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var measure in matrix.RowMeasures)
        {
            if (measure is null || string.IsNullOrWhiteSpace(measure.Title) || !names.Add(measure.Title) ||
                !Enum.IsDefined(measure.AggregateKind) ||
                measure.AggregateKind != MatrixAggregateKind.Count && string.IsNullOrWhiteSpace(measure.ValueExpression))
                throw new ReportLayoutException($"Matrix {matrix.Name} 的行指标需要唯一标题、有效聚合和对应的输入表达式。");
        }
        return matrix.RowMeasures.ToArray();
    }

    /// <summary>将各指标的实值行按分组交错排列。仅保留一次重复表头，行标题的跨度随指标数扩展。</summary>
    /// <param name="tables">共用有序轴的指标表，首表已合并标题，其余表仍为未压缩的逻辑表格。</param>
    /// <param name="measures">与输入表一一对应的指标定义。</param>
    /// <param name="matrix">提供指标标题及列宽的原模板，不修改其角色样式。</param>
    /// <param name="token">逐行检查取消。</param>
    private static void InterleaveMeasures(TableLayoutContent[] tables, MatrixMeasureDefinition?[] measures, MatrixObject matrix, CancellationToken token)
    {
        var result = tables[0];
        int left = result.HeaderColumnCount;
        int top = result.HeaderRowCount;
        var header = result.Rows[0].Cells;
        int valueCount = header.Sum(cell => cell.ColumnSpan) - left;

        // 左上角可能横向合并，插入位置由实际占用列数决定。指标标题跨过所有列轴层级。
        int position = 0, used = 0;
        while (used < left) used += header[position++].ColumnSpan;
        var title = CreateCell(matrix.MeasureHeaderText);
        MatrixAppearanceResolver.Apply(title, measures[0]?.Appearance?.Headers.FirstOrDefault()?.RowHeaders.FirstOrDefault()
            ?? matrix.Appearance?.Headers.FirstOrDefault()?.RowHeaders.LastOrDefault());
        title.RowSpan = top;
        if (left == 1 && top == 1 && measures[0]?.Appearance?.Headers.FirstOrDefault()?.RowHeaders.FirstOrDefault()?.ColumnSpan == 2)
            header[0].ColumnSpan = 2;
        else header.Insert(position, title);
        // 自动测量通过角色数组确定逻辑总列数，必须与物理列宽和新增标题列同步扩展。
        result.MatrixColumnSizes.Insert(left, matrix.MeasureHeaderSize ?? result.MatrixColumnSizes[left - 1]);
        if (result.ColumnWidths.Count > 0)
            result.ColumnWidths.Insert(left, MatrixColumnWidthResolver.Resolve(matrix.MeasureHeaderSize,
                result.ColumnWidths[left - 1], matrix.RowHeaderMinWidth));
        result.HeaderColumnCount++;

        var rows = result.Rows.Take(top).ToList();
        for (int index = top; index < result.Rows.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var main = result.Rows[index];
            int labelCount = main.Cells.Count - valueCount;
            foreach (var label in main.Cells.Take(labelCount))
            {
                label.RowSpan *= measures.Length;
                label.MatrixParentHeader = true;
            }
            var heading = CreateCell(measures[0]!.Title);
            MatrixAppearanceResolver.Apply(heading, main.MatrixAppearance?.RowHeaders.LastOrDefault());
            main.Cells.Insert(labelCount, heading);
            rows.Add(main);

            // 后续表的左侧占位全部由第一项的纵向跨度负责，只取本指标的原生数值格和格式。
            for (int metric = 1; metric < measures.Length; metric++)
            {
                token.ThrowIfCancellationRequested();
                var row = tables[metric].Rows[index];
                row.Cells.RemoveRange(0, left);
                var label = CreateCell(measures[metric]!.Title);
                MatrixAppearanceResolver.Apply(label, row.MatrixAppearance?.RowHeaders.LastOrDefault());
                row.Cells.Insert(0, label);
                rows.Add(row);
            }
        }
        result.Rows = rows;
    }

    /// <summary>按行或列建立主指标的叶分组合计，供多级排序复用。只处理实际存在的稀疏交叉桶。</summary>
    /// <param name="buckets">过滤后主指标的稀疏交叉桶。</param>
    /// <param name="kind">主指标聚合方式，平均值沿用记录数权重。</param>
    /// <param name="byRow">按行组或列组构建索引。</param>
    /// <param name="token">合并原始桶和各层分组时的取消令牌。</param>
    /// <returns>给定同父级分组的叶路径后返回其合计，不重新求值或修改顺序。</returns>
    private static Func<IEnumerable<DimensionKey>, double?> GroupTotals(
        Dictionary<(string Row, string Column), AggregateBucket> buckets, MatrixAggregateKind kind, bool byRow, CancellationToken token)
    {
        Dictionary<string, AggregateBucket> totals = new(StringComparer.Ordinal);
        foreach (var (key, bucket) in buckets)
        {
            token.ThrowIfCancellationRequested();
            string id = byRow ? key.Row : key.Column;
            if (!totals.TryGetValue(id, out var total)) totals[id] = total = new AggregateBucket();
            total.Merge(bucket, kind);
        }
        return keys =>
        {
            var total = new AggregateBucket();
            foreach (var key in keys)
            {
                token.ThrowIfCancellationRequested();
                // 交互排序可能仅保留一列的有效交叉桶。缺少该列的行仍参加排序，值保持为空。
                if (totals.TryGetValue(key.Id, out var current)) total.Merge(current, kind);
            }
            return total.GetValue(kind);
        };
    }
}

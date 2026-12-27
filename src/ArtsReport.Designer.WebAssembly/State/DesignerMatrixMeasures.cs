using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>矩阵行指标编辑规则。宿主在同一编辑快照中调用以下操作，保留原单指标配置以便切回。</summary>
internal static class DesignerMatrixMeasures
{
    /// <summary>首次添加时复用现有单指标定义，其后添加默认计数项。标题按本矩阵已用名称自动避重。</summary>
    /// <param name="matrix">当前选中并由编辑快照保护的矩阵。</param>
    internal static void Add(MatrixObject matrix)
    {
        int index = 1;
        while (matrix.RowMeasures.Any(item => string.Equals(item.Title, $"指标{index}", StringComparison.OrdinalIgnoreCase))) index++;
        matrix.RowMeasures.Add(new MatrixMeasureDefinition
        {
            Title = $"指标{index}",
            ValueExpression = matrix.ValueExpression,
            AggregateKind = matrix.RowMeasures.Count == 0 && !string.IsNullOrWhiteSpace(matrix.ValueExpression)
                ? matrix.AggregateKind : MatrixAggregateKind.Count,
        });
    }

    /// <summary>将某一指标移到相邻位置。首项始终作为按合计排序时的依据。</summary>
    /// <param name="matrix">被编辑的矩阵。</param>
    /// <param name="measure">原集合中的指标实例。</param>
    /// <param name="offset">向上为负一，向下为一。无效位置保持现状。</param>
    internal static void Move(MatrixObject matrix, MatrixMeasureDefinition measure, int offset)
    {
        var items = matrix.RowMeasures;
        int index = items.IndexOf(measure);
        int next = index + offset;
        if (index < 0 || next < 0 || next >= items.Count) return;
        (items[index], items[next]) = (items[next], items[index]);
    }

    /// <summary>检查标题、表达式输入是否齐全，避免预览前难以定位的无效指标。</summary>
    /// <param name="matrix">当前选中的矩阵。</param>
    /// <returns>可显示的中文校验信息，空字符串表示有效。</returns>
    internal static string Validate(MatrixObject matrix)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var measure in matrix.RowMeasures)
        {
            if (string.IsNullOrWhiteSpace(measure.Title) || !names.Add(measure.Title)) return "指标标题不能为空或重复。";
            if (measure.AggregateKind != MatrixAggregateKind.Count && string.IsNullOrWhiteSpace(measure.ValueExpression))
                return $"请填写“{measure.Title}”的数值表达式。";
        }
        return "";
    }
}

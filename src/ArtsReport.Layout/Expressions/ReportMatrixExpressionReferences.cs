using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>发现Matrix可能参与逐记录求值的模板表达式，复用正式维度优先级与聚合政策，不执行或读取记录。</summary>
public static class ReportMatrixExpressionReferences
{
    /// <summary>列出过滤、生效行列维度与非Count聚合输入，保留源维度集合一基物理下标。</summary>
    /// <param name="matrix">要检查的实际模板组件。</param>
    /// <returns>表达式及模板属性路径；不承诺数据源存在、过滤通过或实际有记录。</returns>
    public static IReadOnlyList<(string Expression, string Property)> Find(MatrixObject matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        List<(string Expression, string Property)> result = [];
        if (!string.IsNullOrWhiteSpace(matrix.FilterExpression)) result.Add((matrix.FilterExpression, nameof(matrix.FilterExpression)));
        result.AddRange(DimensionExpressions(matrix.RowDimensions, matrix.RowExpression, nameof(matrix.RowDimensions), nameof(matrix.RowExpression)));
        result.AddRange(DimensionExpressions(matrix.ColumnDimensions, matrix.ColumnExpression, nameof(matrix.ColumnDimensions), nameof(matrix.ColumnExpression)));
        if (matrix.Advanced?.SecondaryExpression is { } secondary && !string.IsNullOrWhiteSpace(secondary))
            result.Add((secondary, "Advanced/SecondaryExpression"));
        if (matrix.RowMeasures.Count == 0 && UsesValue(matrix) && !string.IsNullOrWhiteSpace(matrix.ValueExpression))
            result.Add((matrix.ValueExpression, nameof(matrix.ValueExpression)));
        for (int index = 0; index < matrix.RowMeasures.Count; index++)
        {
            var measure = matrix.RowMeasures[index];
            if (measure.AggregateKind != MatrixAggregateKind.Count && !string.IsNullOrWhiteSpace(measure.ValueExpression))
                result.Add((measure.ValueExpression, $"RowMeasures/{index + 1}/ValueExpression"));
        }
        return result;
    }

    /// <summary>列出原生角区在有效维度范围内可能物化的源格，沿正式维度优先级，不按合并跨度跳过覆盖格。</summary>
    /// <param name="matrix">待分析矩阵定义，不修改源格或解析数据表。</param>
    /// <returns>实际源格引用及一基物理模板路径；关闭原生角区或缺有效维度时为空，不保证表或记录存在。</returns>
    public static IReadOnlyList<(TableCell Cell, string Property)> NativeCornerCells(MatrixObject matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        List<(TableCell Cell, string Property)> result = [];
        if (!matrix.UseNativeCorner || matrix.Appearance is not { } appearance) return result;
        // 表头行数来自列维度层数，角区列数来自行维度层数；有效维度筛选与运行列表共用。
        int rows = DimensionExpressions(matrix.ColumnDimensions, matrix.ColumnExpression, nameof(matrix.ColumnDimensions), nameof(matrix.ColumnExpression)).Count;
        int columns = DimensionExpressions(matrix.RowDimensions, matrix.RowExpression, nameof(matrix.RowDimensions), nameof(matrix.RowExpression)).Count;
        for (int row = 0; row < Math.Min(rows, appearance.Headers.Count); row++)
        for (int column = 0; column < Math.Min(columns, appearance.Headers[row].RowHeaders.Count); column++)
            result.Add((appearance.Headers[row].RowHeaders[column], $"Appearance/Headers/{row + 1}/RowHeaders/{column + 1}"));
        return result;
    }

    /// <summary>维度是否生效与运行列表共用，空项不掩盖兼容属性回退。</summary>
    internal static bool IsActiveDimension(MatrixDimensionDefinition dimension) => !string.IsNullOrWhiteSpace(dimension.Expression);

    /// <summary>Count不读取聚合输入；其他聚合仍由正式值转换流程处理空值。</summary>
    internal static bool UsesValue(MatrixObject matrix) => matrix.AggregateKind != MatrixAggregateKind.Count;

    /// <summary>保留物理出现序号；重复引用同一对象不通过IndexOf压成第一次位置。</summary>
    internal static IReadOnlyList<(string Expression, string Property)> DimensionExpressions(
        IReadOnlyList<MatrixDimensionDefinition> dimensions, string? legacyExpression, string collection, string legacyProperty)
    {
        var result = dimensions.Select((dimension, index) => (dimension, index)).Where(item => IsActiveDimension(item.dimension))
            .Select(item => (Expression: item.dimension.Expression, Property: $"{collection}/{item.index + 1}/Expression")).ToList();
        if (result.Count == 0 && !string.IsNullOrWhiteSpace(legacyExpression)) result.Add((legacyExpression, legacyProperty));
        return result;
    }
}

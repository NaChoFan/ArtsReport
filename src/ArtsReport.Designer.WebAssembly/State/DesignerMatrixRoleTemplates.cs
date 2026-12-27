using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>维护交叉表列尺寸与外观的角色槽位；槽位跟随层号而非绑定字段身份。</summary>
internal static class DesignerMatrixRoleTemplates
{
    /// <summary>配置存在时按有效维度同步数量，保留已有前缀尺寸，新增角色使用零值基线；未开启不自动创建。</summary>
    public static void Synchronize(MatrixObject matrix)
    {
        int rowCount = Count(matrix.RowDimensions, matrix.RowExpression);
        int columnCount = Count(matrix.ColumnDimensions, matrix.ColumnExpression);
        if (matrix.ColumnSizes is MatrixColumnSizeTemplate sizes)
        {
            Resize(sizes.RowHeaders, rowCount);
            Resize(sizes.Subtotals, Math.Max(0, columnCount - 1));
            sizes.Total ??= new();
        }
        if (matrix.Appearance is not MatrixAppearanceTemplate appearance) return;
        Resize(appearance.Headers, columnCount);
        Resize(appearance.Subtotals, Math.Max(0, rowCount - 1));
        appearance.Total ??= new();
        foreach (var row in appearance.Headers.Concat(appearance.Subtotals).Append(appearance.Detail).Append(appearance.Total))
        {
            Resize(row.RowHeaders, rowCount);
            Resize(row.Subtotals, Math.Max(0, columnCount - 1));
            row.Total ??= new();
        }
    }

    /// <summary>有效集合优先，集合全空时沿用旧表达式，与运行时过滤空维度的契约一致。</summary>
    private static int Count(IReadOnlyList<MatrixDimensionDefinition> dimensions, string? expression)
    {
        int count = dimensions.Count(item => !string.IsNullOrWhiteSpace(item.Expression));
        return count > 0 ? count : string.IsNullOrWhiteSpace(expression) ? 0 : 1;
    }

    /// <summary>只调整角色槽位数，不写回设计宽度或挪用其他角色的尺寸。</summary>
    private static void Resize<T>(List<T> sizes, int count) where T : new()
    {
        if (sizes.Count > count) sizes.RemoveRange(count, sizes.Count - count);
        while (sizes.Count < count) sizes.Add(new());
    }
}

using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>负责交叉表行为的初始值和联动修改。调用方在一次设计器快照中提交完整操作。</summary>
internal static class DesignerMatrixBehavior
{
    /// <summary>创建单层指标的表头、明细和总计角色，三行之间不共用单元格。</summary>
    /// <returns>可由外观编辑器调整的独立模板。</returns>
    internal static MatrixAppearanceTemplate NewMeasureStyle() => new()
    {
        Headers = [new() { RowHeaders = [new()], Total = new() }],
        Detail = new() { RowHeaders = [new()], Total = new() },
        Total = new() { RowHeaders = [new()], Total = new() },
    };

    /// <summary>增加一个按聚合值显示的矩形。首项始终可见，后续项默认紧邻上一项并提高门槛。</summary>
    /// <param name="matrix">当前矩阵，保留既有标题和外观。</param>
    internal static void AddMark(MatrixObject matrix)
    {
        var previous = matrix.Indicators.LastOrDefault();
        int index = matrix.Indicators.Count + 1;
        while (matrix.Indicators.Any(mark => mark.Name == $"Mark{index}")) index++;
        var mark = new MatrixIndicatorMark
        {
            Name = $"Mark{index}",
            Minimum = previous is null ? null : (previous.Minimum ?? 0) + 100,
            Left = previous is null ? 1 : previous.Left + previous.Width + .25,
        };
        matrix.Indicators.Add(mark);
        matrix.Appearance ??= new();
        DesignerMatrixRoleTemplates.Synchronize(matrix);
        var padding = matrix.Appearance.Detail.Detail.Padding ??= new();
        padding.Left = Math.Max(padding.Left, mark.Left + mark.Width + 1);
    }

    /// <summary>在明细格中创建可继续编辑的隔行色或首层维度条件。条件只读取当前矩阵的执行帧。</summary>
    /// <param name="matrix">当前矩阵。</param>
    /// <param name="stripe">为真时按行号交替着色，否则比较第一层数值列维度。</param>
    internal static void AddCondition(MatrixObject matrix, bool stripe)
    {
        matrix.Appearance ??= new();
        DesignerMatrixRoleTemplates.Synchronize(matrix);
        matrix.Appearance.Detail.Detail.ConditionalFormats.Add(new()
        {
            Condition = stripe ? $"{matrix.Name}.RowIndex % 2 != 0" : $"(int){matrix.Name}.ColumnValues[0] == 1",
            Background = stripe ? "#edf4fc" : "#fff1d0",
        });
    }

    /// <summary>配置单层交叉格的明细目标。关闭后清除角色引用，无链接时移除专用悬停色。</summary>
    /// <param name="matrix">保持原始分组值的矩阵。</param>
    /// <param name="role">行头、列头或正文角色。</param>
    /// <param name="link">限定目标页或外部模板，空值用于删除。</param>
    internal static void SetLink(MatrixObject matrix, string role, ReportHyperlink? link)
    {
        switch (role)
        {
            case "row": matrix.RowHeaderLink = link; break;
            case "column": matrix.ColumnHeaderLink = link; break;
            case "detail": matrix.DetailCellLink = link; break;
            default: throw new ArgumentOutOfRangeException(nameof(role));
        }
        if (link is not null) matrix.HoverBackground ??= MatrixGlassFill.Create("#ff8c00", .2);
        else if (matrix.RowHeaderLink is null && matrix.ColumnHeaderLink is null && matrix.DetailCellLink is null)
            matrix.HoverBackground = null;
    }
}

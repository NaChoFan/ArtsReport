using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>在交叉明细格内用统一形状布局物化阈值标记。全部已激活标记使用最高命中档的颜色，空交叉按零计算。</summary>
    /// <param name="cell">已经完成汇总的明细格。</param>
    /// <param name="marks">按门槛从低到高排列的可编辑标记。</param>
    private static void AddMatrixIndicators(TableLayoutCell cell, IReadOnlyList<MatrixIndicatorMark> marks)
    {
        double value = cell.MatrixAggregateValue ?? 0;
        var active = marks.TakeWhile(item => item.Minimum is null || value >= item.Minimum).ToArray();
        if (active.Length == 0) return;
        cell.Components = active.Select(item => new LayoutComponent
        {
            SourceName = item.Name,
            ComponentKind = nameof(ShapeObject),
            Bounds = new(item.Left, item.Top, item.Width, item.Height),
            Content = new ShapeLayoutContent
            {
                Kind = ShapeKind.Rectangle, FillColor = active[^1].Color, StrokeColor = item.BorderColor, StrokeWidth = .75,
            },
        }).ToArray();
    }

    /// <summary>布局前验证矩形几何、颜色和档位。只有首项可以不指定最低值。</summary>
    /// <param name="marks">当前矩阵的标记列表。</param>
    private static void ValidateMatrixIndicators(IReadOnlyList<MatrixIndicatorMark> marks)
    {
        for (int index = 0; index < marks.Count; index++)
        {
            var mark = marks[index];
            if (mark.Minimum is double minimum && !double.IsFinite(minimum) ||
                index > 0 && (mark.Minimum is null || mark.Minimum <= marks[index - 1].Minimum) ||
                !(mark.Width > 0 && mark.Height > 0 && double.IsFinite(mark.Width) && double.IsFinite(mark.Height) &&
                    double.IsFinite(mark.Left) && double.IsFinite(mark.Top)) ||
                !IsMarkColor(mark.Color) || !IsMarkColor(mark.BorderColor))
                throw new ReportLayoutException("矩阵标记需要递增的有限门槛、有效的矩形尺寸及六位 RGB 颜色。");
        }
    }

    /// <summary>仅允许与网页、PDF 和打印端兼容的十六进制颜色。</summary>
    private static bool IsMarkColor(string value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}

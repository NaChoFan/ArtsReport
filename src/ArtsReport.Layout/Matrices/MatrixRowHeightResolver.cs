using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>Matrix固定行高、自动行高及合并补差共用的角色边界，避免不同路径忽略限制。</summary>
internal static class MatrixRowHeightResolver
{
    /// <summary>拒绝非有限/负值及矛盾边界；零最大值表示不限，未指定最小值使用0.1毫米可分页下限。</summary>
    internal static double Resolve(double value, MatrixRowAppearance? definition)
    {
        double minimum = definition?.MinHeight ?? 0, maximum = definition?.MaxHeight ?? 0;
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum < 0 || maximum < 0)
            throw new ReportLayoutException("Matrix行高限制必须为非负有限毫米值。");
        double lower = Math.Max(.1, minimum), upper = maximum > 0 ? maximum : double.PositiveInfinity;
        if (upper < lower) throw new ReportLayoutException("Matrix最大行高小于有效最小行高。");
        return Math.Clamp(value, lower, upper);
    }
}

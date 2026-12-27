namespace ArtsReport.Core;

/// <summary>
/// 定义按聚合数值区间触发的 Matrix 单元格样式规则；多条匹配规则按声明顺序叠加。
/// </summary>
public sealed class MatrixCellStyleRule
{
    /// <summary>获取或设置规则名称，便于设计器识别。</summary>
    public string Name { get; set; } = "条件样式";
    /// <summary>获取或设置包含边界的最小聚合值；为空表示不限制下界。</summary>
    public double? MinimumValue { get; set; }
    /// <summary>获取或设置包含边界的最大聚合值；为空表示不限制上界。</summary>
    public double? MaximumValue { get; set; }
    /// <summary>获取或设置规则应用目标。</summary>
    public MatrixCellStyleTarget Target { get; set; } = MatrixCellStyleTarget.Detail;
    /// <summary>获取或设置前景色覆盖值。</summary>
    public string? Foreground { get; set; }
    /// <summary>获取或设置背景色覆盖值。</summary>
    public string? Background { get; set; }
    /// <summary>获取或设置字体大小覆盖值。</summary>
    public double? FontSize { get; set; }
    /// <summary>获取或设置加粗覆盖值。</summary>
    public bool? Bold { get; set; }
    /// <summary>获取或设置斜体覆盖值。</summary>
    public bool? Italic { get; set; }

    /// <summary>判断给定聚合值和单元格种类是否匹配本规则。</summary>
    /// <param name="value">聚合结果；无结果时不匹配。</param>
    /// <param name="isTotal">是否为合计或小计单元格。</param>
    /// <returns>满足目标和数值区间时返回 <see langword="true"/>。</returns>
    public bool Matches(double? value, bool isTotal)
    {
        if (value is null) return false;
        if (Target == MatrixCellStyleTarget.Detail && isTotal) return false;
        if (Target == MatrixCellStyleTarget.Totals && !isTotal) return false;
        return (MinimumValue is null || value.Value >= MinimumValue.Value)
            && (MaximumValue is null || value.Value <= MaximumValue.Value);
    }
}

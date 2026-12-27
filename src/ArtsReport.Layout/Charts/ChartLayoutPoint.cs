namespace ArtsReport.Layout;

/// <summary>
/// 表示图表中的一个数据点。
/// </summary>
public sealed class ChartLayoutPoint
{
    /// <summary>
    /// 获取或设置分类名称。
    /// </summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置数值。
    /// </summary>
    public double Value { get; set; }
}

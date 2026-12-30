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

    /// <summary>获取或设置此点是否代表排名外记录的汇总。分类文字重复时仍可独立着色。</summary>
    public bool IsCollected { get; set; }

    /// <summary>获取或设置气泡大小、范围端点或开低收等附加纵坐标。</summary>
    public double[]? AdditionalValues { get; set; }
}

namespace ArtsReport.Core;

/// <summary>
/// 定义 Matrix 的一个行维度或列维度，包括表达式、标题和排序方向。
/// </summary>
public sealed class MatrixDimensionDefinition
{
    /// <summary>获取或设置维度表达式。</summary>
    public string Expression { get; set; } = string.Empty;

    /// <summary>获取或设置维度标题；为空时使用表达式。</summary>
    public string? Title { get; set; }

    /// <summary>获取或设置同父组内原始维度值的排序方向；数值/日期按类型比较，字符串保留文本排序，None 保留兄弟维度首次出现顺序，各父组连续展开。</summary>
    public ReportSortDirection SortDirection { get; set; }

    /// <summary>获取或设置同父分组按主指标聚合结果排序，默认按原始维度值排序。方向为 None 时仍保留首次出现顺序。</summary>
    public bool SortByTotal { get; set; }

    /// <summary>获取或设置正整数维度值的一起始显示名称列表。仅替换分组标题，不改变键值、排序和汇总。</summary>
    public List<string> DisplayLabels { get; set; } = [];
}

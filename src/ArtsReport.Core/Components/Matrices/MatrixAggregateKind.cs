namespace ArtsReport.Core;

/// <summary>
/// 指定交叉表单元格使用的聚合方式。
/// </summary>
public enum MatrixAggregateKind
{
    /// <summary>对数值求和。</summary>
    Sum,

    /// <summary>统计记录数量。</summary>
    Count,

    /// <summary>计算数值平均值。</summary>
    Average,

    /// <summary>选择最小数值。</summary>
    Minimum,

    /// <summary>选择最大数值。</summary>
    Maximum,
}

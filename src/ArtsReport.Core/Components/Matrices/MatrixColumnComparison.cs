namespace ArtsReport.Core;

/// <summary>在已排序的单层动态列之后比较同一行的两个真实聚合值。空单元格、无匹配列或分母为零时输出空值。</summary>
public sealed class MatrixColumnComparison
{
    /// <summary>获取或设置附加列的显示标题。该标题只作为静态文本处理。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>获取或设置要比较的目标列键。和基准键同时留空时根据排序后的位置选择。</summary>
    public string? TargetKey { get; set; }

    /// <summary>获取或设置基准列键。指定时需与目标键一起匹配单层列标题。</summary>
    public string? BaselineKey { get; set; }

    /// <summary>获取或设置未指定列键时是否比较最后一列与倒数第二列。默认比较第二列与首列。</summary>
    public bool UseLastPair { get; set; }

    /// <summary>获取或设置是否用目标值除以基准值。默认计算目标值减去基准值。</summary>
    public bool Ratio { get; set; }

    /// <summary>获取或设置附加列的毫米尺寸及自动测量策略，空值时沿用普通数据列。</summary>
    public MatrixColumnSize? Size { get; set; }

    /// <summary>获取或设置附加列标题的静态字体、边框和背景。文字始终来源于标题属性。</summary>
    public TableCell? Header { get; set; }

    /// <summary>获取或设置明细行比较值的外观和独立数字格式，公式由比较设置决定。</summary>
    public TableCell? Detail { get; set; }

    /// <summary>获取或设置总计行比较值的外观和独立数字格式，空值时沿用明细格外观。</summary>
    public TableCell? Total { get; set; }
}

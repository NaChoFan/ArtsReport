using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>表示完成表达式计算后的一个图表数据系列。</summary>
public sealed class ChartLayoutSeries
{
    /// <summary>获取或设置系列名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置系列专用图表类型；为空时由输出端继承图表根类型。</summary>
    public ChartKind? Kind { get; set; }

    /// <summary>获取或设置系列颜色覆盖。</summary>
    public string? Color { get; set; }

    /// <summary>获取或设置折线数据点的标记样式；为空表示由输出端使用默认样式。</summary>
    public string? MarkerStyle { get; set; }

    /// <summary>获取或设置系列数据点。</summary>
    public List<ChartLayoutPoint> Points { get; set; } = [];
}

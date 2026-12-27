namespace ArtsReport.Core;

/// <summary>
/// 定义设计器第一版支持维护的图表类型。
/// </summary>
public enum ChartKind
{
    /// <summary>
    /// 柱状图。
    /// </summary>
    Bar,

    /// <summary>
    /// 折线图。
    /// </summary>
    Line,

    /// <summary>
    /// 饼图。
    /// </summary>
    Pie,

    /// <summary>面积图（折线下方半透明着色）。</summary>
    Area = 3,

    /// <summary>堆积柱状图（按类目纵向累加各系列值）。</summary>
    StackedBar = 4,

    /// <summary>环形图（带中心留白的饼图）。</summary>
    Doughnut = 5,

    /// <summary>雷达图（多维度极坐标网状对比）。</summary>
    Radar = 6,

    /// <summary>横向条形图（适合长分类名排名对比）。</summary>
    HorizontalBar = 7,
}

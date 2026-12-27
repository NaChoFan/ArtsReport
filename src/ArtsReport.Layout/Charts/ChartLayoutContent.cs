using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示图表组件布局内容。
/// </summary>
public sealed class ChartLayoutContent
{
    /// <summary>
    /// 获取或设置图表标题。
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置图表类型。
    /// </summary>
    public ChartKind Kind { get; set; }

    /// <summary>
    /// 获取或设置图表数据点集合。
    /// </summary>
    public List<ChartLayoutPoint> Points { get; set; } = [];

    /// <summary>
    /// 获取或设置渲染诊断信息。为空表示可以正常渲染。
    /// </summary>
    public string? DiagnosticMessage { get; set; }

    /// <summary>
    /// 获取或设置命名数据系列；旧布局仅有 <see cref="Points"/> 时由输出器视为单系列。
    /// </summary>
    public List<ChartLayoutSeries> Series { get; set; } = [];

    /// <summary>获取或设置是否显示图例。</summary>
    public bool ShowLegend { get; set; } = true;

    /// <summary>获取或设置图例位置。</summary>
    public ChartLegendPosition LegendPosition { get; set; } = ChartLegendPosition.Right;

    /// <summary>获取或设置分类轴标题。</summary>
    public string? CategoryAxisTitle { get; set; }

    /// <summary>获取或设置数值轴标题。</summary>
    public string? ValueAxisTitle { get; set; }

    /// <summary>获取或设置数值轴是否显示主网格线。</summary>
    public bool ShowMajorGridLines { get; set; } = true;

    /// <summary>获取或设置数值轴是否显示次网格线。</summary>
    public bool ShowMinorGridLines { get; set; }

    /// <summary>获取或设置数值轴最小值；为空时由电子表格应用自动计算。</summary>
    public double? ValueAxisMinimum { get; set; }

    /// <summary>获取或设置数值轴最大值；为空时由电子表格应用自动计算。</summary>
    public double? ValueAxisMaximum { get; set; }

    /// <summary>获取或设置数值轴主刻度间隔；为空时自动计算。</summary>
    public double? ValueAxisMajorUnit { get; set; }

    /// <summary>获取或设置数值轴次刻度间隔；为空时自动计算。</summary>
    public double? ValueAxisMinorUnit { get; set; }

    /// <summary>获取或设置数值轴数字格式代码，例如 #,##0.00 或 0%。</summary>
    public string? ValueAxisNumberFormat { get; set; }
}

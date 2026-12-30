namespace ArtsReport.Core;

/// <summary>
/// 表示报表中的图表组件，保存图表类型和数据绑定字段。
/// </summary>
public sealed class ChartObject : ReportComponent
{
    /// <summary>
    /// 获取或设置图表标题。
    /// </summary>
    public string Title { get; set; } = "图表";

    /// <summary>
    /// 获取或设置图表类型。
    /// </summary>
    public ChartKind Kind { get; set; } = ChartKind.Bar;

    /// <summary>
    /// 获取或设置图表读取的数据源名称。为空时使用报表中的第一个数据源。
    /// </summary>
    public string? DataSourceName { get; set; }

    /// <summary>获取或设置逐记录筛选条件。各系列在分组和汇总前，以自己的当前数据源和报表参数求值。</summary>
    public string? FilterExpression { get; set; }

    /// <summary>
    /// 获取或设置分类字段或表达式。
    /// </summary>
    public string? CategoryExpression { get; set; }

    /// <summary>
    /// 获取或设置数值字段或表达式。
    /// </summary>
    public string? ValueExpression { get; set; }

    /// <summary>
    /// 获取或设置命名数据系列集合。集合为空时继续使用 <see cref="ValueExpression"/> 作为兼容系列。
    /// </summary>
    public List<ChartSeriesDefinition> Series { get; set; } = [];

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

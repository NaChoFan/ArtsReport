namespace ArtsReport.Core;

/// <summary>
/// 定义报表声明式运行汇总的聚合类型，对应 FastReport TotalType。
/// </summary>
public enum ReportTotalKind
{
    /// <summary>数值求和。</summary>
    Sum,

    /// <summary>最小值。</summary>
    Min,

    /// <summary>最大值。</summary>
    Max,

    /// <summary>算术平均值。</summary>
    Avg,

    /// <summary>记录计数。</summary>
    Count,

    /// <summary>去重计数。</summary>
    CountDistinct,
}

/// <summary>
/// 表示报表字典中的声明式运行汇总定义，在指定数据带逐行累计并在指定输出带后重置。
/// </summary>
public sealed class ReportTotal
{
    /// <summary>获取或设置汇总名称，表达式中可通过 [Totals.名称] 或 [名称] 引用。</summary>
    public string Name { get; set; } = "Total";

    /// <summary>获取或设置汇总聚合类型。</summary>
    public ReportTotalKind TotalType { get; set; } = ReportTotalKind.Sum;

    /// <summary>获取或设置参与累计的表达式，例如 [Fields.Amount]；Count 类型可留空。</summary>
    public string Expression { get; set; } = string.Empty;

    /// <summary>获取或设置触发累计的数据带名称；为空时对页面所有 DataBand 累计。</summary>
    public string? EvaluatorBandName { get; set; }

    /// <summary>获取或设置打印并重置该汇总的目标带名称（如 GroupFooter 或 ReportSummary）。</summary>
    public string? PrintOnBandName { get; set; }

    /// <summary>获取或设置是否在目标带打印完成后重置累计值；默认开启。</summary>
    public bool ResetAfterPrint { get; set; } = true;

    /// <summary>获取或设置是否在页脚/组头重复打印时重置累计值。</summary>
    public bool ResetOnReprint { get; set; }

    /// <summary>获取或设置可选条件表达式，仅求值为 true 时才计入本次累计。</summary>
    public string? Condition { get; set; }

    /// <summary>获取或设置是否统计不可见行。</summary>
    public bool IncludeInvisibleRows { get; set; }
}

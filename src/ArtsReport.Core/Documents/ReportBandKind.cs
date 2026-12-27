namespace ArtsReport.Core;

/// <summary>
/// 定义报表带类型。
/// </summary>
public enum ReportBandKind
{
    /// <summary>
    /// 报表标题。
    /// </summary>
    ReportTitle,

    /// <summary>
    /// 页眉。
    /// </summary>
    PageHeader,

    /// <summary>
    /// 页面叠加背景；在每个物理页输出一次，但不占用正文流布局空间。
    /// </summary>
    Overlay,

    /// <summary>
    /// 数据带。
    /// </summary>
    Data,

    /// <summary>
    /// 子带；每次父带输出后使用同一数据上下文输出一次。
    /// </summary>
    Child,

    /// <summary>
    /// 分组头。
    /// </summary>
    GroupHeader,

    /// <summary>
    /// 分组脚。
    /// </summary>
    GroupFooter,

    /// <summary>
    /// 页脚。
    /// </summary>
    PageFooter,

    /// <summary>
    /// 报表汇总。
    /// </summary>
    ReportSummary,

    /// <summary>数据头带；在对应数据带记录开始前输出，可配置跨页重复。</summary>
    DataHeader = 9,

    /// <summary>数据尾带；在对应数据带全部记录结束后输出，支持数据带级汇总。</summary>
    DataFooter = 10,

    /// <summary>栏头带；在每页页眉之后、正文之前输出，适合多栏或跨页表头。</summary>
    ColumnHeader = 11,

    /// <summary>栏尾带；在每页页脚之前输出，适合页级小计。</summary>
    ColumnFooter = 12,
}

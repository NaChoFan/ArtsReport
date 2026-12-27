using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示布局结果中的报表带。
/// </summary>
public sealed class LayoutBand
{
    /// <summary>
    /// 获取或设置源报表带名称。
    /// </summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置源报表带类型。
    /// </summary>
    public ReportBandKind Kind { get; set; }

    /// <summary>
    /// 获取或设置报表带布局区域。
    /// </summary>
    public LayoutRectangle Bounds { get; set; }

    /// <summary>
    /// 获取或设置报表带中的组件布局项集合。
    /// </summary>
    public List<LayoutComponent> Components { get; set; } = [];
}

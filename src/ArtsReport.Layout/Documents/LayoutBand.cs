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

    /// <summary>获取或设置此行的已求值目录标题，续页重复的带不另建目录项。</summary>
    public string? OutlineText { get; set; }

    /// <summary>
    /// 获取或设置报表带布局区域。
    /// </summary>
    public LayoutRectangle Bounds { get; set; }

    /// <summary>获取或设置已按实际行号解析的报表带背景色，空值表示透明。</summary>
    public string? Background { get; set; }
    /// <summary>获取或设置当前带实例的内嵌背景纹理。</summary>
    public ReportTextureFill? TextureFill { get; set; }

    /// <summary>获取或设置在最终排版矩形上绘制的外框边。</summary>
    public ReportBorderLines BorderLines { get; set; }

    /// <summary>获取或设置报表带外框的线条颜色。</summary>
    public string BorderColor { get; set; } = "#000000";

    /// <summary>获取或设置报表带外框的线条宽度，单位为 96 DPI 下的像素。</summary>
    public double BorderWidth { get; set; } = 1;

    /// <summary>获取或设置报表带外框的线条样式。</summary>
    public ReportBorderStyle BorderStyle { get; set; }

    /// <summary>
    /// 获取或设置报表带中的组件布局项集合。
    /// </summary>
    public List<LayoutComponent> Components { get; set; } = [];
}

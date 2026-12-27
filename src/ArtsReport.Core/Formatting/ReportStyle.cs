namespace ArtsReport.Core;

/// <summary>
/// 表示报表样式定义，用于复用字体、文字填充、背景填充和边框设置。
/// </summary>
public sealed class ReportStyle
{
    /// <summary>
    /// 获取或设置样式名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置字体名称。
    /// </summary>
    public string FontFamily { get; set; } = "Arial";

    /// <summary>
    /// 获取或设置字体大小。
    /// </summary>
    public double FontSize { get; set; } = 10;

    /// <summary>
    /// 获取或设置前景色，使用十六进制颜色值。
    /// </summary>
    public string Foreground { get; set; } = "#000000";

    /// <summary>
    /// 获取或设置背景色，使用十六进制颜色值。
    /// </summary>
    public string? Background { get; set; }

    /// <summary>
    /// 获取或设置是否加粗。
    /// </summary>
    public bool Bold { get; set; }

    /// <summary>
    /// 获取或设置是否斜体。
    /// </summary>
    public bool Italic { get; set; }

    /// <summary>获取或设置普通文本的逐行下划线。只有启用字体分类时生效，不装饰表格或其他组件。</summary>
    public bool Underline { get; set; }

    /// <summary>获取或设置样式包含的边线。</summary>
    public ReportBorderLines BorderLines { get; set; }

    /// <summary>获取或设置样式边框颜色。</summary>
    public string BorderColor { get; set; } = "#000000";

    /// <summary>获取或设置样式边框宽度，使用 FastReport 像素语义宽度。</summary>
    public double BorderWidth { get; set; } = 1;

    /// <summary>获取或设置应用样式时是否覆盖组件字体。</summary>
    public bool ApplyFont { get; set; } = true;

    /// <summary>获取或设置应用样式时是否覆盖组件文字颜色。</summary>
    public bool ApplyTextFill { get; set; } = true;

    /// <summary>获取或设置应用样式时是否覆盖组件背景填充。</summary>
    public bool ApplyFill { get; set; } = true;

    /// <summary>获取或设置应用样式时是否覆盖组件边框。</summary>
    public bool ApplyBorder { get; set; } = true;
}

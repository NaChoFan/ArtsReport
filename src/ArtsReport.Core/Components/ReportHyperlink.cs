namespace ArtsReport.Core;

/// <summary>
/// 定义报表组件超链接的目标类型，对应 FastReport HyperlinkKind。
/// </summary>
public enum ReportHyperlinkKind
{
    /// <summary>无超链接。</summary>
    None,

    /// <summary>外部 URL 链接（仅允许安全协议如 http、https、mailto）。</summary>
    Url,

    /// <summary>跳转到指定物理页码（从 1 开始）。</summary>
    PageNumber,

    /// <summary>跳转到同一报表中的命名书签。</summary>
    Bookmark,

    /// <summary>钻取到明细报表。</summary>
    DetailReport,

    /// <summary>钻取到同一报表中的指定页面。</summary>
    DetailPage,
}

/// <summary>
/// 表示报表组件的交互式超链接配置。
/// </summary>
public sealed class ReportHyperlink
{
    /// <summary>获取或设置超链接目标类型。</summary>
    public ReportHyperlinkKind Kind { get; set; } = ReportHyperlinkKind.None;

    /// <summary>获取或设置静态目标值（URL、页码、书签名或明细路径）。</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>获取或设置动态目标表达式；非空时优先于 <see cref="Value"/> 求值。</summary>
    public string? Expression { get; set; }

    /// <summary>获取或设置明细钻取时传递的参数名称。</summary>
    public string? DetailParameterName { get; set; }

    /// <summary>获取或设置明细报表文件路径或目标页名称。</summary>
    public string? DetailTarget { get; set; }

    /// <summary>获取或设置是否在新窗口或新标签页中打开链接。</summary>
    public bool OpenLinkInNewTab { get; set; }
}

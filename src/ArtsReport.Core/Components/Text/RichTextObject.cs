namespace ArtsReport.Core;

/// <summary>表示支持基础 HTML、FastReport RTF 或纯文本内容的富文本组件。</summary>
public sealed class RichTextObject : ReportComponent
{
    /// <summary>获取或设置富文本原始内容。</summary>
    public string Content { get; set; } = string.Empty;
    /// <summary>获取或设置返回富文本内容的表达式。</summary>
    public string? Expression { get; set; }
    /// <summary>获取或设置 RTF 正文中按出现顺序匹配的表达式显示格式。通用格式保留位置，超出集合时沿用首项。</summary>
    public List<ReportExpressionFormat> Formats { get; set; } = [];
    /// <summary>获取或设置内容是否按 HTML 解释；为假且 IsRtf 未启用时按纯文本处理。</summary>
    public bool IsHtml { get; set; } = true;
    /// <summary>获取或设置内容是否为 RTF；启用时优先于 IsHtml，并保留原始 RTF 供 FRX 无损写回。</summary>
    public bool IsRtf { get; set; }
    /// <summary>获取或设置是否使用 FastReport 旧版的粗粒度分页方式；启用后仅在显式换行边界拆分内容。</summary>
    public bool OldBreakStyle { get; set; }
    /// <summary>获取或设置是否把 RTF 转换为可跨导出器共享的结构化文字片段。</summary>
    public bool ConvertRichText { get; set; } = true;
    /// <summary>获取或设置 RTF 内表达式结果是否继承插入位置的字符格式。</summary>
    public bool KeepExpressionFormat { get; set; }
    /// <summary>获取或设置是否在段落文字中保留 RTF 内嵌图片的位置标记。</summary>
    public bool PicturesInParagraph { get; set; }
}

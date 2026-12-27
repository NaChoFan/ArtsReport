namespace ArtsReport.Layout;
/// <summary>表示求值后的富文本布局内容。</summary>
public sealed class RichTextLayoutContent
{
    /// <summary>获取或设置原始内容。</summary>
    public string Content { get; set; } = string.Empty;
    /// <summary>获取或设置宿主测量后的独立视觉行；为空时保留原导入/绘制策略，不写入Core模板。</summary>
    public List<RichTextMeasuredLine>? MeasuredLines { get; set; }
    /// <summary>获取或设置是否按 HTML 解释。</summary>
    public bool IsHtml { get; set; }
    /// <summary>获取或设置内容是否为 FastReport RichObject 常用的 RTF。</summary>
    public bool IsRtf { get; set; }
    /// <summary>获取或设置是否使用旧版显式换行分页策略。</summary>
    public bool OldBreakStyle { get; set; }
    /// <summary>获取或设置是否把 RTF 转换为结构化字符样式。</summary>
    public bool ConvertRichText { get; set; } = true;
    /// <summary>获取或设置表达式结果是否继承 RTF 插入点格式。</summary>
    public bool KeepExpressionFormat { get; set; }
    /// <summary>获取或设置是否在正文中保留内嵌图片位置标记。</summary>
    public bool PicturesInParagraph { get; set; }
}

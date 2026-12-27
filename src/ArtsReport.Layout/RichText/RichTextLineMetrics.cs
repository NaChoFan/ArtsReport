namespace ArtsReport.Layout;

/// <summary>调用方坐标单位中的富文本候选行度量；用于通用折行，不限定为毫米或绑定字体后端。</summary>
public sealed class RichTextLineMetrics
{
    /// <summary>获取或初始化最终样式段累计前进宽度，须非负有限。</summary>
    public double Width { get; init; }
    /// <summary>获取或初始化共同基线行框高度，须正有限且与宽度使用相同单位。</summary>
    public double Height { get; init; }
}

/// <summary>通用富文本折行结果；高度采用测量回调单位，毫米宿主转换后才交给布局快照。</summary>
public sealed class RichTextVisualLine
{
    /// <summary>获取或初始化独立的有序文字样式段。</summary>
    public IReadOnlyList<RichTextLayoutRun> Runs { get; init; } = [];
    /// <summary>获取或初始化原文显式段落序号。</summary>
    public int ParagraphIndex { get; init; }
    /// <summary>获取或初始化该视觉行的实际前进宽度。</summary>
    public double Width { get; init; }
    /// <summary>获取或初始化该视觉行的共同基线高度。</summary>
    public double Height { get; init; }
}

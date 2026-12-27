namespace ArtsReport.Layout;

/// <summary>一次富文本测量产生的独立视觉行；保存文字样式而不持有本机字体或模板对象。</summary>
public sealed class RichTextMeasuredLine
{
    /// <summary>获取或设置视觉行的正有限毫米高度。</summary>
    public double Height { get; set; }
    /// <summary>获取或设置原始显式段落序号；旧分页模式只在序号变化时拆分。</summary>
    public int ParagraphIndex { get; set; }
    /// <summary>获取或设置当前视觉行的有序样式片段；空行允许空集合。</summary>
    public List<RichTextLayoutRun> Runs { get; set; } = [];
    /// <summary>创建独立行及样式副本，避免测量器、分页片段和导出器相互改写。</summary>
    /// <returns>不含源集合引用的副本。</returns>
    public RichTextMeasuredLine Clone() => new() { Height = Height, ParagraphIndex = ParagraphIndex,
        Runs = Runs.Select(run => run.WithText(run.Text)).ToList() };
}

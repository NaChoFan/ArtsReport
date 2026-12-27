namespace ArtsReport.Core;

/// <summary>指定文本超出组件边界时的裁剪或省略方式。</summary>
public enum TextTrimming
{
    /// <summary>直接裁剪，不添加省略号。</summary>
    None,
    /// <summary>按字符边界裁剪。</summary>
    Character,
    /// <summary>按单词边界裁剪。</summary>
    Word,
    /// <summary>按字符裁剪并添加省略号。</summary>
    EllipsisCharacter,
    /// <summary>按单词裁剪并添加省略号。</summary>
    EllipsisWord,
}

/// <summary>指定文本溢出时的自动缩小策略。</summary>
public enum TextAutoShrinkMode
{
    /// <summary>不自动缩小字体。</summary>
    None,
    /// <summary>缩小字体直到内容适合或达到最小字号。</summary>
    FontSize,
}

namespace ArtsReport.Core;

/// <summary>
/// 定义文本水平对齐方式。
/// </summary>
public enum TextHorizontalAlignment
{
    /// <summary>
    /// 左对齐。
    /// </summary>
    Left,

    /// <summary>
    /// 居中对齐。
    /// </summary>
    Center,

    /// <summary>
    /// 右对齐。
    /// </summary>
    Right,

    /// <summary>两端对齐。自动折行时扩展行内空隙，段末和显式换行前的最后一行保持左对齐。</summary>
    Justify,
}

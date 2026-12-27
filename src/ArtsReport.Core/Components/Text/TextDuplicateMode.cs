namespace ArtsReport.Core;

/// <summary>
/// 指定 DataBand 相邻记录产生相同文本时的输出方式，对应 FastReport TextObject.Duplicates。
/// </summary>
public enum TextDuplicateMode
{
    /// <summary>保留每条记录中的重复文本对象。</summary>
    Show,

    /// <summary>隐藏重复文本的整个对象，包括背景和边框。</summary>
    Hide,

    /// <summary>只清空重复对象的文字，继续保留背景和边框。</summary>
    Clear,

    /// <summary>把同页、同列内连续且相同的文本对象纵向合并为一个对象。</summary>
    Merge,
}

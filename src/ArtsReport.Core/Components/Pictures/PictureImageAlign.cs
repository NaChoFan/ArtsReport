namespace ArtsReport.Core;

/// <summary>
/// 定义图片在内容区域中的九宫格对齐位置；<see cref="None"/> 与 FastReport 默认行为一致，按左上角放置。
/// </summary>
public enum PictureImageAlign
{
    /// <summary>不显式指定对齐位置，按左上角放置。</summary>
    None,

    /// <summary>顶部左对齐。</summary>
    Top_Left,

    /// <summary>顶部居中。</summary>
    Top_Center,

    /// <summary>顶部右对齐。</summary>
    Top_Right,

    /// <summary>垂直居中并左对齐。</summary>
    Center_Left,

    /// <summary>水平和垂直居中。</summary>
    Center_Center,

    /// <summary>垂直居中并右对齐。</summary>
    Center_Right,

    /// <summary>底部左对齐。</summary>
    Bottom_Left,

    /// <summary>底部居中。</summary>
    Bottom_Center,

    /// <summary>底部右对齐。</summary>
    Bottom_Right,
}

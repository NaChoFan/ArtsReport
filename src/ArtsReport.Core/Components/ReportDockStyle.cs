namespace ArtsReport.Core;

/// <summary>定义组件在所属容器剩余区域中的停靠方式。</summary>
public enum ReportDockStyle
{
    /// <summary>不使用停靠布局。</summary>
    None,

    /// <summary>停靠到剩余区域左侧，并占满其高度。</summary>
    Left,

    /// <summary>停靠到剩余区域顶部，并占满其宽度。</summary>
    Top,

    /// <summary>停靠到剩余区域右侧，并占满其高度。</summary>
    Right,

    /// <summary>停靠到剩余区域底部，并占满其宽度。</summary>
    Bottom,

    /// <summary>占满全部剩余区域。</summary>
    Fill,
}

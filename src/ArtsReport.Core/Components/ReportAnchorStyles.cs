namespace ArtsReport.Core;

/// <summary>
/// 定义组件随所属容器尺寸变化时保持相对距离的边缘组合。
/// </summary>
[Flags]
public enum ReportAnchorStyles
{
    /// <summary>不锚定任何边缘；容器变化时组件在对应方向保持居中。</summary>
    None = 0,

    /// <summary>锚定左边缘。</summary>
    Left = 1,

    /// <summary>锚定上边缘。</summary>
    Top = 2,

    /// <summary>锚定右边缘。</summary>
    Right = 4,

    /// <summary>锚定下边缘。</summary>
    Bottom = 8,
}

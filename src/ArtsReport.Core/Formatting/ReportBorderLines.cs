namespace ArtsReport.Core;

/// <summary>定义报表组件需要绘制的边框线。</summary>
[Flags]
public enum ReportBorderLines
{
    /// <summary>不绘制边框。</summary>
    None = 0,
    /// <summary>左边框。</summary>
    Left = 1,
    /// <summary>上边框。</summary>
    Top = 2,
    /// <summary>右边框。</summary>
    Right = 4,
    /// <summary>下边框。</summary>
    Bottom = 8,
    /// <summary>绘制全部边框。</summary>
    All = Left | Top | Right | Bottom,
}

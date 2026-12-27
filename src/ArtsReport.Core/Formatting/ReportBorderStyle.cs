namespace ArtsReport.Core;

/// <summary>边线的原生样式声明；能保存声明不代表当前所有绘制端已实现，运行时须检查能力。</summary>
public enum ReportBorderStyle
{
    /// <summary>连续实线。</summary>
    Solid,
    /// <summary>重复短划线。</summary>
    Dash,
    /// <summary>重复点线。</summary>
    Dot,
    /// <summary>短划线与一点交替。</summary>
    DashDot,
    /// <summary>短划线与两点交替。</summary>
    DashDotDot,
    /// <summary>两条平行边线，不等同于加粗实线。</summary>
    Double,
    /// <summary>原生自定义样式标识；未定义图案时不能推断成其他样式。</summary>
    Custom,
}

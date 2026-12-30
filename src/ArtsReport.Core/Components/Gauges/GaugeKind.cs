namespace ArtsReport.Core;

/// <summary>仪表的读数显示方式。</summary>
public enum GaugeKind
{
    /// <summary>圆形或扇形刻度盘和指针。</summary>
    Radial,

    /// <summary>带刻度和滑块的直线量尺。</summary>
    Linear,

    /// <summary>双侧直线刻度。旧式外观保留数值条。</summary>
    Simple,

    /// <summary>连续填充或独立滑块的百分比进度条。</summary>
    Progress,
}

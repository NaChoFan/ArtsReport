namespace ArtsReport.Core;

/// <summary>仪表的读数显示方式。</summary>
public enum GaugeKind
{
    /// <summary>半圆刻度盘和指针。</summary>
    Radial,

    /// <summary>带刻度和滑块的直线量尺。</summary>
    Linear,

    /// <summary>从最小值起填充的进度条。</summary>
    Simple,
}

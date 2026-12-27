namespace ArtsReport.Core;

/// <summary>
/// 定义上方组件动态增长或收缩后，当前组件的纵向跟随方式。
/// </summary>
public enum ReportComponentShiftMode
{
    /// <summary>无论是否与上方动态组件水平相交，都跟随其运行时高度变化。</summary>
    Always,

    /// <summary>仅在与上方动态组件水平相交时跟随高度变化。</summary>
    WhenOverlapped,

    /// <summary>始终保持设计期顶部位置。</summary>
    Never,
}

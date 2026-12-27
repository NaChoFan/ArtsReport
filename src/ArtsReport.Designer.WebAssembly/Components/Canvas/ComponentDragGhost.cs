namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>描述移动组件时显示的整体轮廓和目标带提示。</summary>
/// <param name="Left">相对左边界的横坐标，单位为毫米。</param>
/// <param name="PageTop">相对页面顶部的纵坐标，单位为毫米。</param>
/// <param name="LocalTop">相对放置区域顶部的纵坐标，单位为毫米。</param>
/// <param name="Width">宽度。</param>
/// <param name="Height">高度。</param>
/// <param name="Count">随指针移动的组件数。</param>
/// <param name="TargetBandName">目标带或容器的显示名称。</param>
internal sealed record ComponentDragGhost(
    double Left,
    double PageTop,
    double LocalTop,
    double Width,
    double Height,
    int Count,
    string TargetBandName);

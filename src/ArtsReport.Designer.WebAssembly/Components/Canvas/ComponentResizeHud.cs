namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>描述缩放时跟随组件显示的尺寸和方向。</summary>
/// <param name="Left">相对左边界的横坐标，单位为毫米。</param>
/// <param name="PageTop">相对页面顶部的纵坐标，单位为毫米。</param>
/// <param name="LocalTop">相对放置区域顶部的纵坐标，单位为毫米。</param>
/// <param name="Width">宽度。</param>
/// <param name="Height">高度。</param>
/// <param name="Direction">当前缩放方向的中文说明。</param>
internal sealed record ComponentResizeHud(
    double Left,
    double PageTop,
    double LocalTop,
    double Width,
    double Height,
    string Direction);

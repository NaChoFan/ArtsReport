namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 描述可滚动画布在浏览器客户区中的位置、当前偏移和内容范围。
/// </summary>
/// <param name="Left">画布客户区左边界，单位为 CSS 像素。</param>
/// <param name="Top">画布客户区上边界，单位为 CSS 像素。</param>
/// <param name="Width">画布可视宽度，单位为 CSS 像素。</param>
/// <param name="Height">画布可视高度，单位为 CSS 像素。</param>
/// <param name="ScrollLeft">当前水平滚动偏移，单位为 CSS 像素。</param>
/// <param name="ScrollTop">当前垂直滚动偏移，单位为 CSS 像素。</param>
/// <param name="ScrollWidth">画布内容总宽度，单位为 CSS 像素。</param>
/// <param name="ScrollHeight">画布内容总高度，单位为 CSS 像素。</param>
public readonly record struct DesignerScrollViewport(
    double Left,
    double Top,
    double Width,
    double Height,
    double ScrollLeft,
    double ScrollTop,
    double ScrollWidth,
    double ScrollHeight);

/// <summary>
/// 描述一次画布自动滚屏应产生的实际水平和垂直位移。
/// </summary>
/// <param name="Left">水平滚动位移；正数向右，负数向左。</param>
/// <param name="Top">垂直滚动位移；正数向下，负数向上。</param>
public readonly record struct DesignerScrollDelta(double Left, double Top);

/// <summary>
/// 计算组件拖动、缩放和框选接近画布边缘时的渐进自动滚屏位移。
/// </summary>
public static class DesignerAutoScrollEngine
{
    /// <summary>
    /// 根据指针位置和视口剩余滚动范围计算下一次滚屏位移。
    /// 指针越靠近边缘速度越快，抵达内容边界时返回零，避免累计不存在的坐标偏移。
    /// </summary>
    /// <param name="clientX">指针相对于浏览器客户区的横坐标。</param>
    /// <param name="clientY">指针相对于浏览器客户区的纵坐标。</param>
    /// <param name="viewport">画布视口及当前滚动状态。</param>
    /// <param name="edgeSize">触发滚屏的边缘热区宽度，单位为 CSS 像素。</param>
    /// <param name="maximumStep">单次指针事件允许滚动的最大像素数。</param>
    /// <returns>经过内容边界限制后的实际滚动位移。</returns>
    public static DesignerScrollDelta Calculate(
        double clientX,
        double clientY,
        DesignerScrollViewport viewport,
        double edgeSize = 48,
        double maximumStep = 24)
    {
        if (edgeSize <= 0 || maximumStep <= 0 || viewport.Width <= 0 || viewport.Height <= 0)
        {
            return default;
        }

        double horizontal = CalculateAxis(clientX, viewport.Left, viewport.Width, viewport.ScrollLeft, viewport.ScrollWidth, edgeSize, maximumStep);
        double vertical = CalculateAxis(clientY, viewport.Top, viewport.Height, viewport.ScrollTop, viewport.ScrollHeight, edgeSize, maximumStep);
        return new DesignerScrollDelta(horizontal, vertical);
    }

    private static double CalculateAxis(
        double pointer,
        double viewportStart,
        double viewportSize,
        double scrollOffset,
        double contentSize,
        double edgeSize,
        double maximumStep)
    {
        double viewportEnd = viewportStart + viewportSize;
        double requested = 0;
        if (pointer < viewportStart + edgeSize)
        {
            requested = -ScaleStep(viewportStart + edgeSize - pointer, edgeSize, maximumStep);
        }
        else if (pointer > viewportEnd - edgeSize)
        {
            requested = ScaleStep(pointer - (viewportEnd - edgeSize), edgeSize, maximumStep);
        }

        double maximumOffset = Math.Max(0, contentSize - viewportSize);
        double target = Math.Clamp(scrollOffset + requested, 0, maximumOffset);
        return target - Math.Clamp(scrollOffset, 0, maximumOffset);
    }

    private static double ScaleStep(double penetration, double edgeSize, double maximumStep)
    {
        // 热区刚命中时至少移动 25%，避免高频 Pointer 事件下视觉上仍像没有滚动。
        double ratio = Math.Clamp(penetration / edgeSize, .25, 1);
        return maximumStep * ratio;
    }
}

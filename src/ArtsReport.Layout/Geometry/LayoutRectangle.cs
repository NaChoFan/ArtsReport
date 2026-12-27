namespace ArtsReport.Layout;

/// <summary>
/// 表示布局结果中的矩形区域，单位为毫米。
/// </summary>
public readonly record struct LayoutRectangle(double Left, double Top, double Width, double Height)
{
    /// <summary>
    /// 获取矩形右侧坐标。
    /// </summary>
    public double Right => Left + Width;

    /// <summary>
    /// 获取矩形底部坐标。
    /// </summary>
    public double Bottom => Top + Height;
}

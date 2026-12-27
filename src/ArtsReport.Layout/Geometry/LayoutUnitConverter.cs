namespace ArtsReport.Layout;

/// <summary>
/// 提供布局单位换算能力。
/// </summary>
public static class LayoutUnitConverter
{
    /// <summary>
    /// 获取每英寸对应的毫米数。
    /// </summary>
    public const double MillimetersPerInch = 25.4;

    /// <summary>
    /// 获取默认布局 DPI。
    /// </summary>
    public const double DefaultDpi = ArtsReport.Core.ReportUnitConverter.PixelsPerInch;

    /// <summary>
    /// 将毫米转换为像素。
    /// </summary>
    /// <param name="millimeters">毫米值。</param>
    /// <param name="dpi">目标 DPI。</param>
    /// <returns>像素值。</returns>
    public static double MillimetersToPixels(double millimeters, double dpi = DefaultDpi)
    {
        return millimeters / MillimetersPerInch * dpi;
    }

    /// <summary>把像素转换为毫米，不用历史坐标近似常量3.78来保存物理行距。</summary>
    /// <param name="pixels">像素值。</param>
    /// <param name="dpi">来源DPI，缺省96。</param>
    /// <returns>毫米值。</returns>
    public static double PixelsToMillimeters(double pixels, double dpi = DefaultDpi) => pixels / dpi * MillimetersPerInch;

    /// <summary>把毫米转换为物理磅，委托统一DPI换算，不复制换算常数。</summary>
    /// <param name="millimeters">毫米值。</param>
    /// <returns>物理磅值。</returns>
    public static double MillimetersToPoints(double millimeters) => MillimetersToPixels(millimeters, ArtsReport.Core.ReportUnitConverter.PointsPerInch);
}

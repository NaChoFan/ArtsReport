namespace ArtsReport.Core;

/// <summary>提供模板与渲染端共用的96DPI像素和物理磅换算，不引入布局或导出依赖。</summary>
public static class ReportUnitConverter
{
    /// <summary>获取报表像素语义使用的每英寸像素数。</summary>
    public const double PixelsPerInch = 96;
    /// <summary>获取物理磅单位使用的每英寸点数。</summary>
    public const double PointsPerInch = 72;

    /// <summary>把报表像素转换为物理磅，只换算单位，不规范非法数值或施加描边下限。</summary>
    /// <param name="pixels">报表像素值。</param>
    /// <returns>对应物理磅值。</returns>
    public static double PixelsToPoints(double pixels) => pixels * (PointsPerInch / PixelsPerInch);

    /// <summary>把物理磅转换为报表像素，只换算单位，不规范非法数值或施加描边下限。</summary>
    /// <param name="points">物理磅值。</param>
    /// <returns>对应96DPI像素值。</returns>
    public static double PointsToPixels(double points) => points * (PixelsPerInch / PointsPerInch);
}

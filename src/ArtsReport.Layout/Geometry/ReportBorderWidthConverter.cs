using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>把报表普通边框的96DPI像素语义转换为物理磅，不用于Shape/Line专用磅笔画。</summary>
public static class ReportBorderWidthConverter
{
    /// <summary>规范普通边框像素宽度，非有限或非正数回退1像素，合法宽度不改变。</summary>
    /// <param name="pixelWidth">待规范的普通边框宽度。</param>
    /// <returns>可继续转换或输出的正有限像素宽度。</returns>
    public static double NormalizePixels(double pixelWidth) => double.IsFinite(pixelWidth) && pixelWidth > 0 ? pixelWidth : 1;

    /// <summary>将普通边框像素宽度转换为磅；非有限或非正输入沿用1像素回退，输出端另施加其合法范围。</summary>
    /// <param name="pixelWidth">模板或布局中的普通边框像素宽度。</param>
    /// <returns>对应物理磅，1像素等于0.75磅。</returns>
    public static double ToPoints(double pixelWidth) =>
        ReportUnitConverter.PixelsToPoints(NormalizePixels(pixelWidth));
}

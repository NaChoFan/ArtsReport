using ArtsReport.Layout;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>以固定的全角、半角及字体表比例复现普通文字测量边界，无需在测试机安装指定字体。</summary>
internal sealed class LegacyMetricProbe : IReportFontMetricsProvider
{
    /// <summary>按单个汉字一 em、西文半 em 计算合成行的前进量。</summary>
    /// <param name="text">只包含中西文基本字符的待测字符串。</param>
    /// <param name="style">布局已应用的字号。</param>
    /// <returns>未加任何外伸留量的毫米宽度。</returns>
    public double MeasureWidth(string text, LayoutComponent style)
        => text.Sum(character => char.IsAscii(character) ? .5 : 1) * (style.FontSize ?? 10) * 25.4 / 72;

    /// <summary>模拟 em 为 256、升部 220、降部和外部行距均为 36 的字体。</summary>
    /// <param name="style">布局已应用的字号。</param>
    /// <returns>以毫米为单位的主字体垂直度量。</returns>
    public ReportFontMetrics MeasureFontMetrics(LayoutComponent style)
    {
        double unit = (style.FontSize ?? 10) * 25.4 / 72 / 256;
        return new() { Ascent = 220 * unit, Descent = 36 * unit, Leading = 36 * unit };
    }
}

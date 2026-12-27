namespace ArtsReport.Layout;

/// <summary>字体或本行实际字体包络的推荐毫米垂直指标；上升与下降均为距离而非带方向的坐标，不等同所有字形的墨迹边界。</summary>
public sealed class ReportFontMetrics
{
    /// <summary>获取或初始化基线向上的非负毫米距离。</summary>
    public double Ascent { get; init; }
    /// <summary>获取或初始化基线向下的非负毫米距离。</summary>
    public double Descent { get; init; }
    /// <summary>获取或初始化推荐行间留白，非负毫米距离。</summary>
    public double Leading { get; init; }
}

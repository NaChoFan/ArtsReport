namespace ArtsReport.Core;

/// <summary>
/// 表示 FastReport 邮政编码对象，使用分段笔画绘制数字邮编。
/// 该对象主要兼容符合 GOST R 51506-99 外观的信封邮编区域。
/// </summary>
public sealed class ZipCodeObject : TextObject
{
    /// <summary>获取或设置邮编段数量；FastReport 默认值为 6。</summary>
    public int SegmentCount { get; set; } = 6;

    /// <summary>获取或设置单个邮编段宽度，单位为毫米。</summary>
    public double SegmentWidth { get; set; } = 5;

    /// <summary>获取或设置单个邮编段高度，单位为毫米。</summary>
    public double SegmentHeight { get; set; } = 10;

    /// <summary>获取或设置相邻邮编段原点之间的距离，单位为毫米。</summary>
    public double Spacing { get; set; } = 9;

    /// <summary>获取或设置是否绘制每个邮编段的辅助网格。</summary>
    public bool ShowGrid { get; set; } = true;

    /// <summary>获取或设置是否绘制供邮政自动识别使用的顶部定位标记。</summary>
    public bool ShowMarkers { get; set; } = true;
}

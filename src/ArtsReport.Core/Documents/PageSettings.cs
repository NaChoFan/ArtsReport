namespace ArtsReport.Core;

/// <summary>
/// 定义页面双面打印模式，对应 FastReport Duplex。
/// </summary>
public enum PageDuplex
{
    /// <summary>沿用打印机默认设置。</summary>
    Default,

    /// <summary>单面打印。</summary>
    Simplex,

    /// <summary>双面长边翻转（垂直）。</summary>
    Vertical,

    /// <summary>双面短边翻转（水平）。</summary>
    Horizontal,
}

/// <summary>
/// 表示页面尺寸、方向和边距等打印版式设置。
/// </summary>
public sealed class PageSettings
{
    /// <summary>
    /// 获取或设置页面宽度，单位为毫米。
    /// </summary>
    public double Width { get; set; } = 210;

    /// <summary>
    /// 获取或设置页面高度，单位为毫米。
    /// </summary>
    public double Height { get; set; } = 297;

    /// <summary>
    /// 获取或设置左边距，单位为毫米。
    /// </summary>
    public double LeftMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置右边距，单位为毫米。
    /// </summary>
    public double RightMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置上边距，单位为毫米。
    /// </summary>
    public double TopMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置下边距，单位为毫米。
    /// </summary>
    public double BottomMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置页面方向。
    /// </summary>
    public PageOrientation Orientation { get; set; } = PageOrientation.Portrait;

    /// <summary>
    /// 获取或设置是否启用无限高度模式（常用于热敏小票与连续长表单）；开启时页面高度随正文自动扩展且不按高度拆页。
    /// </summary>
    public bool UnlimitedHeight { get; set; }

    /// <summary>
    /// 获取或设置偶数页是否左右镜像边距（常用于双面装订）。
    /// </summary>
    public bool MirrorMargins { get; set; }

    /// <summary>
    /// 获取或设置页面双面打印模式。
    /// </summary>
    public PageDuplex Duplex { get; set; } = PageDuplex.Default;
}

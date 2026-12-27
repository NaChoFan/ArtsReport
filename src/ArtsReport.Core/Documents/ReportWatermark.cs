namespace ArtsReport.Core;

/// <summary>
/// 定义页面水印文字的旋转方向，对应 FastReport WatermarkTextRotation。
/// </summary>
public enum WatermarkTextRotation
{
    /// <summary>水平显示。</summary>
    Horizontal,

    /// <summary>垂直显示（旋转 90 度）。</summary>
    Vertical,

    /// <summary>正斜向显示（从左下向右上，-45 度）。</summary>
    ForwardDiagonal,

    /// <summary>反斜向显示（从左上向右下，45 度）。</summary>
    BackwardDiagonal,
}

/// <summary>
/// 定义页面水印图片的缩放与平铺模式，对应 FastReport WatermarkImageSize。
/// </summary>
public enum WatermarkImageSize
{
    /// <summary>按原始尺寸居中显示。</summary>
    Normal,

    /// <summary>居中显示。</summary>
    Center,

    /// <summary>拉伸铺满整个页面。</summary>
    Stretch,

    /// <summary>等比缩放适配页面。</summary>
    Zoom,

    /// <summary>平铺重复覆盖页面。</summary>
    Tile,
}

/// <summary>
/// 表示报表页面的文字或图片水印配置，对标 FastReport Watermark。
/// </summary>
public sealed class ReportWatermark
{
    /// <summary>获取或设置是否启用水印。</summary>
    public bool Enabled { get; set; }

    /// <summary>获取或设置水印文本，支持报表表达式（例如 [Parameters.WatermarkText]）。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>获取或设置水印文字字体名称。</summary>
    public string FontFamily { get; set; } = "Arial";

    /// <summary>获取或设置水印文字字号，单位为磅。</summary>
    public double FontSize { get; set; } = 60;

    /// <summary>获取或设置水印文字颜色（支持 #RRGGBB 或 #AARRGGBB）。</summary>
    public string TextColor { get; set; } = "#28808080";

    /// <summary>获取或设置水印文字旋转方向。</summary>
    public WatermarkTextRotation TextRotation { get; set; } = WatermarkTextRotation.ForwardDiagonal;

    /// <summary>获取或设置水印文字是否绘制在正文内容之上；默认在正文之上半透明叠加。</summary>
    public bool ShowTextOnTop { get; set; } = true;

    /// <summary>获取或设置可选水印图片 Base64 内容。</summary>
    public string? ImageBase64 { get; set; }

    /// <summary>获取或设置水印图片缩放模式。</summary>
    public WatermarkImageSize ImageSize { get; set; } = WatermarkImageSize.Zoom;

    /// <summary>获取或设置水印图片透明度（0 为完全不透明，1 为完全透明）。</summary>
    public double ImageTransparency { get; set; }

    /// <summary>获取或设置水印图片是否绘制在正文内容之上；默认作为页面背景。</summary>
    public bool ShowImageOnTop { get; set; }
}

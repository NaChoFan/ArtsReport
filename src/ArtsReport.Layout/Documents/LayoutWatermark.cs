using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示完成表达式求值后的布局页面水印快照，供 HTML、PDF 和 SVG 渲染器一致绘制。
/// </summary>
public sealed class LayoutWatermark
{
    /// <summary>获取或设置水印显示文本。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>获取或设置水印文字字体名称。</summary>
    public string FontFamily { get; set; } = "Arial";

    /// <summary>获取或设置水印文字字号，单位为磅。</summary>
    public double FontSize { get; set; } = 60;

    /// <summary>获取或设置水印文字颜色。</summary>
    public string TextColor { get; set; } = "#28808080";

    /// <summary>获取或设置水印文字旋转方向。</summary>
    public WatermarkTextRotation TextRotation { get; set; } = WatermarkTextRotation.ForwardDiagonal;

    /// <summary>获取或设置水印文字是否绘制在页面正文之上。</summary>
    public bool ShowTextOnTop { get; set; } = true;

    /// <summary>获取或设置可选水印图片 Base64 数据。</summary>
    public string? ImageBase64 { get; set; }

    /// <summary>获取或设置水印图片缩放模式。</summary>
    public WatermarkImageSize ImageSize { get; set; } = WatermarkImageSize.Zoom;

    /// <summary>获取或设置水印图片透明度（0-1）。</summary>
    public double ImageTransparency { get; set; }

    /// <summary>获取或设置水印图片是否绘制在页面正文之上。</summary>
    public bool ShowImageOnTop { get; set; }
}

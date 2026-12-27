using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示图片组件布局内容。
/// </summary>
public sealed class PictureLayoutContent
{
    /// <summary>获取或设置准备结果中的原生图片格式声明；null表示未指定。仅保留声明，不用它推断或重新编码已冻结的图片字节。</summary>
    public string? NativeImageFormat { get; set; }

    /// <summary>
    /// 获取或设置图片来源。
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置图片来源类型。
    /// </summary>
    public PictureSourceKind SourceKind { get; set; }

    /// <summary>
    /// 获取或设置图片缩放方式。
    /// </summary>
    public PictureSizeMode SizeMode { get; set; }

    /// <summary>获取或设置图片在内容区域中的九宫格对齐位置。</summary>
    public PictureImageAlign ImageAlign { get; set; }

    /// <summary>获取或设置图片内容的裁剪形状。</summary>
    public PictureShape Shape { get; set; }

    /// <summary>获取或设置加载失败时是否输出错误占位。</summary>
    public bool ShowErrorImage { get; set; }

    /// <summary>获取或设置需要精确替换为全透明的 RGB 色键。</summary>
    public string? TransparentColor { get; set; }

    /// <summary>获取或设置规范到 0-359 度的顺时针旋转角度。</summary>
    public int Angle { get; set; }

    /// <summary>获取或设置是否以灰度方式输出。</summary>
    public bool Grayscale { get; set; }

    /// <summary>获取或设置规范到 0-1 的透明度。</summary>
    public double Transparency { get; set; }

    /// <summary>获取或设置是否按原始像素尺寸平铺。</summary>
    public bool Tile { get; set; }

    /// <summary>获取或设置规范后的左内边距。</summary>
    public double PaddingLeft { get; set; }

    /// <summary>获取或设置规范后的上内边距。</summary>
    public double PaddingTop { get; set; }

    /// <summary>获取或设置规范后的右内边距。</summary>
    public double PaddingRight { get; set; }

    /// <summary>获取或设置规范后的下内边距。</summary>
    public double PaddingBottom { get; set; }
}

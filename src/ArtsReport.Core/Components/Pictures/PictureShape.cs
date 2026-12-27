namespace ArtsReport.Core;

/// <summary>
/// 定义图片内容的商业版裁剪形状。
/// </summary>
public enum PictureShape
{
    /// <summary>矩形，不额外裁剪。</summary>
    Rectangle,

    /// <summary>圆角矩形。</summary>
    RoundRectangle,

    /// <summary>椭圆。</summary>
    Ellipse,

    /// <summary>上顶点三角形。</summary>
    Triangle,

    /// <summary>菱形。</summary>
    Diamond,
}

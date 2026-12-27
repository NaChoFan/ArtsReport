using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>使用毫米表示的单个幻灯片对象，两种格式共用同一绘制顺序和坐标。</summary>
/// <param name="Bounds">相对物理页面的矩形。</param>
/// <param name="Name">来源名称。</param>
/// <param name="Text">非空引用表示可编辑文本框。</param>
/// <param name="Style">字体及段落样式。</param>
/// <param name="Shape">基础图形种类。</param>
/// <param name="Fill">背景色。</param>
/// <param name="Stroke">轮廓色。</param>
/// <param name="Width">笔画宽度，单位毫米。</param>
/// <param name="Line">是否为线段。</param>
/// <param name="Reverse">反向对角线。</param>
/// <param name="Dashed">是否使用虚线。</param>
/// <param name="Image">包中的媒体路径。</param>
/// <param name="Opacity">图片不透明度，范围 0 到 1。</param>
/// <param name="Points">折线或多边形的百分比顶点，其他形状不需要该数据。</param>
internal sealed record SlideDrawing(LayoutRectangle Bounds, string Name, string? Text = null, LayoutComponent? Style = null,
    ShapeKind Shape = ShapeKind.Rectangle, string? Fill = null, string? Stroke = null, double Width = 0,
    bool Line = false, bool Reverse = false, bool Dashed = false, string? Image = null, double Opacity = 1,
    IReadOnlyList<ShapePoint>? Points = null)
{
    /// <summary>段落、旋转和自动换行参数。</summary>
    internal TextLayoutContent? Options => Style?.Content as TextLayoutContent;

    /// <summary>统一普通文本与水印的字体大小，限制到演示软件支持的值。</summary>
    internal double FontSize => Style?.FontSize is double size && double.IsFinite(size) ? Math.Clamp(size, 1, 4000) : 10;

    /// <summary>返回适用于演示软件的 RGB 色值，半透明文字按白底混合。</summary>
    /// <param name="value">RGB 或 ARGB 十六进制值。</param>
    /// <returns>不含井号的 RGB 值，无效或透明时为空。</returns>
    internal static string? Color(string? value)
    {
        string? hex = value?.Trim().TrimStart('#');
        if (hex is not { Length: 6 or 8 } || !hex.All(Uri.IsHexDigit)) return null;
        if (hex.Length == 6) return hex.ToUpperInvariant();
        var bytes = Convert.FromHexString(hex);
        if (bytes[0] == 0) return null;
        for (int i = 1; i < 4; i++) bytes[i] = (byte)(255 - (255 - bytes[i]) * bytes[0] / 255);
        return Convert.ToHexString(bytes, 1, 3);
    }
}

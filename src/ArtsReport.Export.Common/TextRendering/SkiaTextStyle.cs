using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>提供PNG绘制与SVG后端测量共用的字体选择，避免粗斜体与默认字体不一致。</summary>
internal static class SkiaTextStyle
{
    /// <summary>创建由调用方释放的字体实例，显式消费粗体和斜体组合。</summary>
    public static SKTypeface CreateTypeface(LayoutComponent component)
    {
        return SKTypeface.FromFamilyName(component.FontFamily ?? "Microsoft YaHei", CreateFontStyle(component)) ?? SKTypeface.Default;
    }

    /// <summary>所有回退字体段与主字体使用同一粗斜体策略。</summary>
    internal static SKFontStyle CreateFontStyle(LayoutComponent component) => (component.Bold, component.Italic) switch
    { (true, true) => SKFontStyle.BoldItalic, (true, false) => SKFontStyle.Bold, (false, true) => SKFontStyle.Italic, _ => SKFontStyle.Normal };
}

using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>只解析字体名称之后的样式列表，避免把字体族中的 Bold、Italic 等词误作字形。</summary>
    /// <param name="font">原生 Font 组合值，兼容逗号和竖线分隔的多个标志。</param>
    /// <returns>区分名称与完整标志后的粗体、斜体和下划线开关。</returns>
    private static (bool Bold, bool Italic, bool Underline) ReadFontFlags(string font)
    {
        int separator = font.IndexOf(',');
        if (separator < 0) return default;
        int start = font.IndexOf("style=", separator, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return default;
        string[] flags = font[(start + 6)..].Split(new[] { ',', '|' }, StringSplitOptions.TrimEntries);
        return (flags.Contains("Bold", StringComparer.OrdinalIgnoreCase),
            flags.Contains("Italic", StringComparer.OrdinalIgnoreCase),
            flags.Contains("Underline", StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>FRX Font是组合值；保留产品局部字体的空值继承意图，避免只改字号就把字体固定成Arial。</summary>
    private static void WriteComponentFontInheritance(XElement element, ReportComponent component)
    {
        if (component is TextObject { SuppressStyleUnderline: true } and not (CellularTextObject or ZipCodeObject))
            element.SetAttributeValue("ArtsReport.SuppressStyleUnderline", true);
        if (element.Attribute("Font") is null) return;
        if (component.FontFamily is null) element.SetAttributeValue("ArtsReport.FontFamilyNull", true);
        if (component.FontSize is null) element.SetAttributeValue("ArtsReport.FontSizeNull", true);
        if (component.Bold is null) element.SetAttributeValue("ArtsReport.BoldNull", true);
        if (component.Italic is null) element.SetAttributeValue("ArtsReport.ItalicNull", true);
    }

    /// <summary>只有显式产品继承标记才覆盖已解析的原生Font；不改变无扩展原生模板的默认语义。</summary>
    private static void ReadComponentFontInheritance(XElement element, ReportComponent component)
    {
        if (component is TextObject text and not (CellularTextObject or ZipCodeObject))
            text.SuppressStyleUnderline = GetBool(element, "ArtsReport.SuppressStyleUnderline", false);
        if (GetBool(element, "ArtsReport.FontFamilyNull", false)) component.FontFamily = null;
        if (GetBool(element, "ArtsReport.FontSizeNull", false)) component.FontSize = null;
        if (GetBool(element, "ArtsReport.BoldNull", false)) component.Bold = null;
        if (GetBool(element, "ArtsReport.ItalicNull", false)) component.Italic = null;
    }
}

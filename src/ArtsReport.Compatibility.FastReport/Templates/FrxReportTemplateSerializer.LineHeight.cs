using System.Xml.Linq;
using System.Globalization;
using System.Xml;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    // 原生为绝对像素，产品旧LineHeight为倍率；独立毫米字段保留绝对量，不能按导入时字号冻结倍率。
    private static void ReadTextLineHeight(TextObject text, XElement element)
    {
        double native = ReadLineHeightValue(element, "LineHeight");
        if (element.Attribute("ArtsReport.LineHeightRatio") is not null || element.Attribute("ArtsReport.FixedLineHeight") is not null)
        {
            text.LineHeight = ReadLineHeightValue(element, "ArtsReport.LineHeightRatio");
            text.FixedLineHeight = ReadLineHeightValue(element, "ArtsReport.FixedLineHeight");
        }
        else text.FixedLineHeight = LayoutUnitConverter.PixelsToMillimeters(native);
    }

    private static double ReadLineHeightValue(XElement element, string name)
    {
        if (element.Attribute(name) is not XAttribute attribute) return 0;
        if (!double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || value < 0)
        {
            string objectName = (string?)element.Attribute("Name") ?? element.Name.LocalName;
            if (objectName.Length > 80) objectName = objectName[..80] + "…";
            IXmlLineInfo location = element;
            throw new ReportTemplateSerializationException($"FRX {element.Name.LocalName}.{name}必须为非负有限行高（对象{objectName}，第{location.LineNumber}行，第{location.LinePosition}列）。");
        }
        return value;
    }

    /// <summary>倍率以产品扩展保留，原生属性写当前有效字体下的像素。仅处理本次生成树，不修改源模型或运行全局状态。</summary>
    private static void NormalizeWrittenLineHeights(XElement root)
    {
        Dictionary<string, XElement> styles = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement style in root.Element("Styles")?.Elements("Style") ?? [])
            if (!string.IsNullOrWhiteSpace((string?)style.Attribute("Name"))) styles.TryAdd((string)style.Attribute("Name")!, style);
        foreach (XElement text in root.Descendants().Where(element => element.Name.LocalName is "TextObject" or "CellularTextObject"))
        {
            _ = ReadLineHeightValue(text, "LineHeight"); _ = ReadLineHeightValue(text, "ArtsReport.FixedLineHeight");
            double ratio = ReadLineHeightValue(text, "ArtsReport.LineHeightRatio");
            if (text.Attribute("ArtsReport.LineHeightRatio") is null || GetDouble(text, "ArtsReport.FixedLineHeight", 0) > 0) continue;
            styles.TryGetValue((string?)text.Attribute("Style") ?? string.Empty, out XElement? style);
            double size = style is not null && GetBool(style, "ApplyFont", true) ? ParseFontSize(GetString(style, "Font") ?? string.Empty, 10) : 10;
            string? inline = GetString(text, "Font");
            if (!string.IsNullOrWhiteSpace(inline)) size = ParseFontSize(inline, size);
            double pixels = ReportUnitConverter.PointsToPixels(size) * ratio;
            if (!double.IsFinite(pixels) || pixels < 0) throw new ReportTemplateSerializationException("FRX行高的字号/倍率换算超出有限像素范围。");
            text.SetAttributeValue("LineHeight", FormatNumber(pixels));
        }
    }
}

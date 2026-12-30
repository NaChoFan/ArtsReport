using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>原生Formats子项无Format.前缀，归一到现有唯一格式解析入口；不复制各类属性规则。</summary>
    private static XElement NormalizeFormatItem(XElement item)
    {
        string name = item.Name.LocalName;
        string kind = name.EndsWith("Format", StringComparison.Ordinal) ? name[..^6] : name;
        var result = new XElement("FormatItem", new XAttribute("Format", kind));
        // Date/Time/Custom节点的Format是显示模式，不是类型标记；节点名称已经确定类型。
        foreach (var attribute in item.Attributes().Where(attribute => attribute.Name.LocalName != "Format" || kind is "Date" or "Time" or "Custom"))
            result.SetAttributeValue("Format." + attribute.Name.LocalName, attribute.Value);
        return result;
    }

    /// <summary>原生集合覆盖单格式，第一项回落到现有NumberFormat/ValueFormat，保证旧公开接口及超范围回退策略稳定。</summary>
    private static XElement PrimaryFormatElement(XElement element)
        => element.Element("Formats")?.Elements().FirstOrDefault() is XElement first ? NormalizeFormatItem(first) : element;

    /// <summary>后续位置保留声明顺序和General占位；未知项宽松回退但不删除位置，诊断由原XML入口给出。</summary>
    private static List<ReportExpressionFormat> ReadAdditionalFormats(XElement element)
        => element.Element("Formats")?.Elements().Skip(1).Select(item =>
        {
            XElement normalized = NormalizeFormatItem(item);
            return new ReportExpressionFormat { NumberFormat = ReadNumberFormat(normalized), ValueFormat = ReadValueFormat(normalized) };
        }).ToList() ?? [];

    /// <summary>富文本使用一个有序集合表示全部插值位置。兼容单个 Format 属性和原生 Formats 节点。</summary>
    /// <param name="element">原始 RichObject 节点。</param>
    /// <returns>未指定显示格式时返回空集合，保留显式声明的通用格式占位。</returns>
    private static List<ReportExpressionFormat> ReadRichTextFormats(XElement element)
    {
        if (element.Attribute("Format") is null && element.Element("Formats")?.Elements().Any() != true) return [];
        return [new() { NumberFormat = ReadNumberFormat(element), ValueFormat = ReadValueFormat(element) }, .. ReadAdditionalFormats(element)];
    }

    /// <summary>集合结构及每个实际子项统一能力检查；非空集合、属性和嵌套节点不能静默丢失。</summary>
    private static bool HasSupportedFormatCollection(XElement element)
    {
        XElement[] collections = element.Elements("Formats").ToArray();
        return collections.Length == 1 && !collections[0].HasAttributes && !HasFormatBodyText(collections[0]) && collections[0].Elements().Any()
            && collections[0].Elements().All(HasSupportedFormatItem);
    }

    /// <summary>每个原生子项复用同一类型及属性门禁，原节点用于精确诊断行列和集合位置。</summary>
    private static bool HasSupportedFormatItem(XElement item)
        => !item.HasElements && !HasFormatBodyText(item) && item.Name.LocalName is "GeneralFormat" or "NumberFormat" or "CurrencyFormat" or "PercentFormat" or "DateFormat" or "TimeFormat" or "CustomFormat" or "BooleanFormat"
            && (item.Name.LocalName is "DateFormat" or "TimeFormat" or "CustomFormat" || item.Attribute("Format") is not XAttribute named || named.Value == item.Name.LocalName[..^6])
            && HasSupportedNativeFormat(NormalizeFormatItem(item));

    /// <summary>优先报告真实未支持的子项；结构错误沿集合定位，宽松模式不会删除位置造成后续错配。</summary>
    private static void DiagnoseFormatCollection(XElement element, ReportLoadOptions options, string code)
    {
        var collections = element.Elements("Formats").ToArray();
        if (collections.Length != 1 || collections[0].HasAttributes || HasFormatBodyText(collections[0]) || !collections[0].Elements().Any())
        {
            ReportUnsupported(collections.FirstOrDefault() ?? element, options, code, "多表达式格式集合结构无法完整恢复；请保留原始模板。");
            return;
        }
        foreach (var item in collections[0].Elements().Where(item => !HasSupportedFormatItem(item)))
            ReportUnsupported(item, options, code, "多表达式格式项类型、属性或嵌套内容无法完整恢复；宽松保留该位置，不代表无损写回。");
    }

    /// <summary>XML缩进空白不算格式业务内容，非空正文/CDATA不能静默丢失。</summary>
    private static bool HasFormatBodyText(XElement element) => element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));

    /// <summary>调用已有单项写出器再去前缀形成原生类型节点，不另建数值/日期/布尔序列化器。</summary>
    private static XElement WriteFormatItem(ReportExpressionFormat format)
    {
        if (format.GetValidationError() is string error) throw new ReportTemplateSerializationException(error);
        XElement temporary = new("Temporary"); WriteNativeFormat(temporary, format.NumberFormat, format.ValueFormat, null);
        string kind = (string?)temporary.Attribute("Format") ?? "General";
        XElement item = new(kind + "Format");
        foreach (var attribute in temporary.Attributes().Where(attribute => attribute.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)))
            item.SetAttributeValue(attribute.Name.LocalName[7..], attribute.Value);
        return item;
    }

    /// <summary>写出多格式集合时第一项沿旧配置，后续位置独立；Excel码属于对象而不是集合显示字段。</summary>
    private static void WriteFormatCollection(XElement element, ReportNumberFormat? number, ReportValueFormat? value, string? excel, IReadOnlyList<ReportExpressionFormat> additional)
    {
        XElement collection = new("Formats", WriteFormatItem(new() { NumberFormat = number, ValueFormat = value }));
        foreach (var format in additional)
        {
            if (format is null) throw new ReportTemplateSerializationException("后续表达式格式项不能为null。");
            collection.Add(WriteFormatItem(format));
        }
        element.Attributes().Where(attribute => attribute.Name.LocalName == "Format" || attribute.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)).Remove();
        element.SetAttributeValue("ArtsReport.ExcelFormat", excel);
        element.Add(collection);
    }
}

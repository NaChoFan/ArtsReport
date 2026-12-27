using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>检查原生格式能力；无类型的历史Format.Format仅保留既有Excel码，不推断日期/自定义显示语义。</summary>
    private static bool HasSupportedNativeFormat(XElement element)
    {
        if (element.Element("Formats") is not null) return HasSupportedFormatCollection(element);
        string? kind = GetString(element, "Format");
        var properties = element.Attributes().Where(attribute => attribute.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)).ToArray();
        if (kind is null or "General")
            return properties.All(attribute => attribute.Name.LocalName == "Format.Format");
        if (ReadValueFormat(element) is ReportValueFormat value)
            return properties.All(attribute => value.Kind == ReportValueFormatKind.Boolean
                ? attribute.Name.LocalName is "Format.TrueText" or "Format.FalseText" : attribute.Name.LocalName == "Format.Format") && value.GetValidationError() is null;
        if (kind is not ("Number" or "Currency" or "Percent")) return false;
        HashSet<string> supported = new(StringComparer.Ordinal) { "Format.Format", "Format.UseLocale", "Format.DecimalDigits", "Format.DecimalSeparator", "Format.GroupSeparator", "Format.CurrencySymbol", "Format.PercentSymbol", "Format.PositivePattern", "Format.NegativePattern" };
        if (properties.Any(attribute => !supported.Contains(attribute.Name.LocalName))) return false;
        if (element.Attribute("Format.UseLocale") is XAttribute locale && !bool.TryParse(locale.Value, out _)) return false;
        try { return ReadNumberFormat(element)?.GetValidationError() is null; }
        catch (ReportTemplateSerializationException) { return false; }
    }

    /// <summary>文本与普通表格共享有损格式诊断；宽松恢复不代表完整保存，请保留原始模板。</summary>
    private static void DiagnoseNativeFormat(XElement element, ReportLoadOptions options, string code)
    {
        if (element.Element("Formats") is not null)
        {
            if (!HasSupportedFormatCollection(element)) DiagnoseFormatCollection(element, options, code);
            return;
        }
        if (!HasSupportedNativeFormat(element))
            ReportUnsupported(element, options, code, "原生格式类型、未知属性或参数尚不能完整恢复；仅保留已识别字段，请保留原始模板。显示格式不等同Excel格式码。");
    }

    /// <summary>原生Date/Time/Custom及Boolean共享值配置；d/t/G与True/False缺省均按原生构造值恢复。</summary>
    private static ReportValueFormat? ReadValueFormat(XElement element)
    {
        element = PrimaryFormatElement(element);
        string? kind = GetString(element, "Format");
        return kind is "Date" or "Time" or "Custom" or "Boolean" ? new ReportValueFormat
        {
            Kind = Enum.Parse<ReportValueFormatKind>(kind),
            Format = GetString(element, "Format.Format") ?? (kind == "Date" ? "d" : kind == "Time" ? "t" : "G"),
            TrueText = GetString(element, "Format.TrueText") ?? "True",
            FalseText = GetString(element, "Format.FalseText") ?? "False",
        } : null;
    }

    /// <summary>原生显示占用Format.Format时，Excel代码使用明确产品扩展；不覆盖或冒充原生显示代码。</summary>
    private static void WriteValueFormat(XElement element, ReportValueFormat? format, string? excelFormat)
    {
        if (format is null) return;
        element.SetAttributeValue("Format", format.Kind);
        element.SetAttributeValue("Format.Format", format.Kind == ReportValueFormatKind.Boolean ? null : format.Format);
        if (format.Kind == ReportValueFormatKind.Boolean)
        {
            element.SetAttributeValue("Format.TrueText", format.TrueText);
            element.SetAttributeValue("Format.FalseText", format.FalseText);
        }
        element.SetAttributeValue("ArtsReport.ExcelFormat", excelFormat);
    }

    /// <summary>写出前拒绝互斥配置，避免重写Format类型后静默丢失另一种策略。</summary>
    private static void WriteNativeFormat(XElement element, ReportNumberFormat? number, ReportValueFormat? value, string? excel, IReadOnlyList<ReportExpressionFormat>? additional = null)
    {
        if ((value?.GetValidationError(number) ?? number?.GetValidationError()) is string error)
            throw new ReportTemplateSerializationException(error);
        WriteNumberFormat(element, number);
        WriteValueFormat(element, value, excel);
        if (additional is { Count: > 0 }) WriteFormatCollection(element, number, value, excel, additional);
    }

    /// <summary>旧模板无类型Format.Format仍沿用Excel解释；原生值显示配置与Excel码独立，Boolean不消费Format.Format。</summary>
    private static string? ReadExcelFormat(XElement element)
        => element.Element("Formats") is null && ReadValueFormat(element) is null ? GetString(element, "Format.Format") ?? GetString(element, "FormatString")
            : GetString(element, "ArtsReport.ExcelFormat") ?? GetString(element, "FormatString");

    /// <summary>原生Number/Currency/Percent格式保留结构语义，不折叠为区域相关的Excel格式码。</summary>
    private static ReportNumberFormat? ReadNumberFormat(XElement element)
    {
        element = PrimaryFormatElement(element);
        string? kind = GetString(element, "Format");
        if (kind is not ("Currency" or "Number" or "Percent")) return null;
        bool currency = kind == "Currency";
        bool percent = kind == "Percent";
        NumberFormatInfo info = CultureInfo.CurrentCulture.NumberFormat;
        int Integer(string name, int fallback)
        {
            string? text = GetString(element, name);
            if (text is null) return fallback;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                throw new ReportTemplateSerializationException($"FRX数字格式属性{name}必须为整数。");
            return value;
        }
        return new() { Currency = currency, Percent = percent, UseLocale = GetBool(element, "Format.UseLocale", true),
            DecimalDigits = element.Attribute("Format.DecimalDigits") is null ? null : Integer("Format.DecimalDigits", 0),
            DecimalSeparator = GetString(element, "Format.DecimalSeparator") ?? (percent ? info.PercentDecimalSeparator : currency ? info.CurrencyDecimalSeparator : info.NumberDecimalSeparator),
            GroupSeparator = GetString(element, "Format.GroupSeparator") ?? (percent ? info.PercentGroupSeparator : currency ? info.CurrencyGroupSeparator : info.NumberGroupSeparator),
            PercentSymbol = GetString(element, "Format.PercentSymbol") ?? info.PercentSymbol,
            CurrencySymbol = GetString(element, "Format.CurrencySymbol") ?? info.CurrencySymbol,
            PositivePattern = Integer("Format.PositivePattern", 0), NegativePattern = Integer("Format.NegativePattern", 0) };
    }

    /// <summary>写出原生格式属性，保持小数位空值和显示/结构化格式独立，产品角色扩展复用同一入口。</summary>
    private static void WriteNumberFormat(XElement element, ReportNumberFormat? format)
    {
        if (format is null) return;
        element.SetAttributeValue("Format", format.Percent ? "Percent" : format.Currency ? "Currency" : "Number");
        element.SetAttributeValue("Format.UseLocale", format.UseLocale);
        element.SetAttributeValue("Format.DecimalDigits", format.DecimalDigits);
        element.SetAttributeValue("Format.DecimalSeparator", format.DecimalSeparator);
        element.SetAttributeValue("Format.GroupSeparator", format.GroupSeparator);
        element.SetAttributeValue("Format.CurrencySymbol", format.CurrencySymbol);
        element.SetAttributeValue("Format.PercentSymbol", format.PercentSymbol);
        element.SetAttributeValue("Format.PositivePattern", format.PositivePattern);
        element.SetAttributeValue("Format.NegativePattern", format.NegativePattern);
    }
}

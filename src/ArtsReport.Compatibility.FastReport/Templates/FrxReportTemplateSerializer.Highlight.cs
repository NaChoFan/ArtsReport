using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>尊重原生Apply标记及构造默认值，产品部分样式扩展保留未填写字段的继承语义。</summary>
    private static List<ReportConditionalFormat> ReadHighlights(XElement cell) => cell.Element("Highlight")?.Elements("Condition").Select(condition =>
    {
        bool partial = GetBool(condition, "ArtsReport.PartialStyle", false);
        string? font = GetString(condition, "Font"); bool applyFont = GetBool(condition, "ApplyFont", false);
        return new ReportConditionalFormat { Condition = NormalizeLocalExpression(condition, GetString(condition, "Expression")) ?? string.Empty,
            Foreground = GetBool(condition, "ApplyTextFill", true) ? NormalizeColor(GetString(condition, "TextFill") ?? GetString(condition, "TextFill.Color"), "#ff0000") : null,
            Background = GetBool(condition, "ApplyFill", false) ? NormalizeColor(GetString(condition, "Fill") ?? GetString(condition, "Fill.Color"), null) : null,
            FontFamily = partial ? GetString(condition, "ArtsReport.FontFamily") : applyFont ? font?.Split(',').FirstOrDefault()?.Trim() ?? "Arial" : null,
            FontSize = partial ? NullableDouble(condition, "ArtsReport.FontSize") : applyFont ? ParseFontSize(font ?? string.Empty, 10) : null,
            Bold = partial ? NullableBool(condition, "ArtsReport.Bold") : applyFont ? font?.Contains("Bold", StringComparison.OrdinalIgnoreCase) == true : null,
            Italic = partial ? NullableBool(condition, "ArtsReport.Italic") : applyFont ? font?.Contains("Italic", StringComparison.OrdinalIgnoreCase) == true : null,
            BorderLines = GetBool(condition, "ApplyBorder", false) && (!partial || condition.Attribute("Border.Lines") is not null) ? ParseBorderLines(GetString(condition, "Border.Lines")) : null,
            BorderColor = GetBool(condition, "ApplyBorder", false) ? NormalizeColor(GetString(condition, "Border.Color"), partial ? null : "#000000") : null,
            BorderWidth = GetBool(condition, "ApplyBorder", false) ? partial ? NullableDouble(condition, "Border.Width") : GetDouble(condition, "Border.Width", 1) : null,
            Visible = partial ? NullableBool(condition, "Visible") : GetBool(condition, "Visible", true) };
    }).ToList() ?? [];

    /// <summary>仅完整恢复已实现的条件属性，透明填充清除、隐藏、子对象及未知交互继续诊断。</summary>
    private static bool HasSupportedHighlights(XElement cell)
    {
        var highlight = cell.Element("Highlight"); if (highlight is null) return true;
        if (cell.Elements("Highlight").Skip(1).Any()) return false;
        return !highlight.HasAttributes && highlight.Elements().All(condition => HasSupportedHighlightCondition(condition, false));
    }

    /// <summary>普通Table单元格保留诊断节点路径及行列号，不在严格模式静默丢弃未知行为。</summary>
    private static void DiagnoseTableCellHighlights(XElement cell, ReportLoadOptions options)
        => DiagnoseHighlights(cell, options, false, "FRX_TABLE_HIGHLIGHT_UNSUPPORTED");

    /// <summary>文本与单元格共用结构诊断，区分对象隐藏与未实现的单元格隐藏。</summary>
    private static void DiagnoseHighlights(XElement element, ReportLoadOptions options, bool allowHidden, string code)
    {
        XElement[] highlights = element.Elements("Highlight").ToArray();
        for (int index = 0; index < highlights.Length; index++)
        {
            XElement highlight = highlights[index];
            if (index > 0 || highlight.HasAttributes)
                ReportUnsupported(highlight, options, code, "重复Highlight节点或未知集合属性不能完整恢复；请保留原始模板。");
            foreach (XElement condition in highlight.Elements())
                if (!HasSupportedHighlightCondition(condition, allowHidden))
                    ReportUnsupported(condition, options, code, "条件含未支持的行为、字体、清除填充、未知/非法属性或子内容；仅恢复已识别属性，请保留原始模板。");
        }
    }

    /// <summary>Matrix严格门禁与普通Table诊断复用同一能力判断，先验证原始词法再验证实际可执行样式。</summary>
    private static bool HasSupportedHighlightCondition(XElement condition, bool allowHidden)
    {
        HashSet<string> attributes = new(StringComparer.Ordinal) { "Expression", "ApplyTextFill", "ApplyFill", "ApplyFont", "ApplyBorder", "TextFill", "TextFill.Color", "Fill", "Fill.Color", "Font", "Border.Lines", "Border.Color", "Border.Width", "Visible", "ArtsReport.PartialStyle", "ArtsReport.FontFamily", "ArtsReport.FontSize", "ArtsReport.Bold", "ArtsReport.Italic" };
        if (condition.Name != "Condition" || condition.HasElements || condition.Attributes().Any(attribute => !attributes.Contains(attribute.Name.ToString()))) return false;
        foreach (string flag in new[] { "ApplyTextFill", "ApplyFill", "ApplyFont", "ApplyBorder", "Visible", "ArtsReport.PartialStyle", "ArtsReport.Bold", "ArtsReport.Italic" })
            if (condition.Attribute(flag) is XAttribute value && !bool.TryParse(value.Value, out _)) return false;
        foreach (string number in new[] { "Border.Width", "ArtsReport.FontSize" })
            if (condition.Attribute(number) is XAttribute value && (!double.TryParse(value.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed))) return false;
        if (!allowHidden && !GetBool(condition, "Visible", true)) return false;
        if (GetBool(condition, "ApplyFont", false) && GetString(condition, "Font") is string font)
        {
            double size = ParseFontSize(font, double.NaN);
            if (!double.IsFinite(size) || size <= 0) return false;
            int styleStart = font.IndexOf("style=", StringComparison.OrdinalIgnoreCase);
            if (styleStart >= 0 && font[(styleStart + 6)..].Split(',', StringSplitOptions.TrimEntries).Any(style =>
                !style.Equals("Regular", StringComparison.OrdinalIgnoreCase) && !style.Equals("Bold", StringComparison.OrdinalIgnoreCase) && !style.Equals("Italic", StringComparison.OrdinalIgnoreCase))) return false;
        }
        if (GetBool(condition, "ApplyFill", false) && NormalizeColor(GetString(condition, "Fill") ?? GetString(condition, "Fill.Color"), null) is null) return false;
        if (GetBool(condition, "ApplyTextFill", true) && (GetString(condition, "TextFill") ?? GetString(condition, "TextFill.Color")) is string foreground && NormalizeColor(foreground, null) is null) return false;
        if (GetBool(condition, "ApplyBorder", false))
        {
            if (GetString(condition, "Border.Color") is string color && NormalizeColor(color, null) is null) return false;
            if (GetString(condition, "Border.Lines") is string lines && (!Enum.TryParse(lines.Replace(";", ",", StringComparison.Ordinal).Replace("|", ",", StringComparison.Ordinal), true, out ReportBorderLines parsed) || (parsed & ~ReportBorderLines.All) != 0)) return false;
        }
        return ReadHighlights(new XElement("TableCell", new XElement("Highlight", new XElement(condition))))[0].GetValidationError(allowHidden) is null;
    }

    /// <summary>原生标记及产品部分字体扩展共同保存，避免将空样式写为Arial10而改变继承。</summary>
    private static XElement? WriteHighlights(IReadOnlyList<ReportConditionalFormat> formats) => formats.Count == 0 ? null : new XElement("Highlight", formats.Select(format =>
    {
        XElement condition = new("Condition", new XAttribute("Expression", format.Condition), new XAttribute("ArtsReport.PartialStyle", true),
            new XAttribute("ApplyFill", format.Background is not null), new XAttribute("ApplyTextFill", format.Foreground is not null), new XAttribute("ApplyFont", false),
            new XAttribute("ApplyBorder", format.BorderLines is not null || format.BorderColor is not null || format.BorderWidth is not null));
        AddAttribute(condition, "Fill", format.Background); AddAttribute(condition, "TextFill", format.Foreground);
        AddAttribute(condition, "ArtsReport.FontFamily", format.FontFamily); AddAttribute(condition, "ArtsReport.FontSize", format.FontSize?.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        AddAttribute(condition, "ArtsReport.Bold", format.Bold?.ToString()); AddAttribute(condition, "ArtsReport.Italic", format.Italic?.ToString());
        AddAttribute(condition, "Border.Lines", format.BorderLines?.ToString()); AddAttribute(condition, "Border.Color", format.BorderColor);
        AddAttribute(condition, "Border.Width", format.BorderWidth?.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); AddAttribute(condition, "Visible", format.Visible?.ToString());
        return condition;
    }));

    /// <summary>可空产品属性未出现时保持继承，不把缺省值误当false或零。</summary>
    private static double? NullableDouble(XElement element, string name) => element.Attribute(name) is null ? null : GetDouble(element, name, 0);
    /// <summary>明确false必须保留。</summary>
    private static bool? NullableBool(XElement element, string name) => element.Attribute(name) is null ? null : GetBool(element, name, false);
}

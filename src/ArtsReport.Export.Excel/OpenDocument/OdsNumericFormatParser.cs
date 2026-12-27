using System.Globalization;
using System.Text;
using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>解析一个Excel数字段的区域、颜色、数字占位和字面量，未知复杂指令明确交回拒绝入口。</summary>
internal static class OdsNumericFormatParser
{
    private const string GeneralCode = "General";
    private static readonly IReadOnlyDictionary<string, string> Colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    { ["Black"] = "#000000", ["Blue"] = "#0000FF", ["Cyan"] = "#00FFFF", ["Green"] = "#00FF00", ["Magenta"] = "#FF00FF", ["Red"] = "#FF0000", ["White"] = "#FFFFFF", ["Yellow"] = "#FFFF00" };

    /// <summary>解析段但不登记样式；全部段验证完成后才由统一目录登记，不能只接受第一段。</summary>
    /// <param name="code">不含未引用段分隔符的完整单段。</param>
    /// <returns>明确可表达的数字/纯文字/空段；未知或畸形时为null。</returns>
    internal static OdsNumericFormatSection? Parse(string code) => ParseCore(code, textSection: false);

    /// <summary>使用相同首部、引号和转义规则解析文字候选，@及文字上下文的General为内容占位，不接受数字/条件指令。</summary>
    /// <param name="code">完整文字段正文，可为空。</param>
    /// <returns>原生text-style定义；未知或畸形时为null。</returns>
    internal static OdsNumericFormatSection? ParseText(string code) => ParseCore(code, textSection: true);

    /// <summary>数字和文字段共用词法入口；文字内容占位只在明确的文字段中启用。</summary>
    /// <param name="code">完整单段代码。</param>
    /// <param name="textSection">是否为明确的文字段；禁止数值占位和比较条件。</param>
    /// <returns>尚未登记的完整定义。</returns>
    private static OdsNumericFormatSection? ParseCore(string code, bool textSection)
    {
        if (!Preamble(ref code, out CultureInfo? culture, out string? color, out string? condition)) return null;
        if (textSection && condition is not null) return null;
        bool hasSourceBody = code.Length > 0;
        if (!textSection && OdsDateTimeStyleConverter.Convert(code) is XElement temporal)
        {
            if (culture is not null) temporal.Add(OdsFormatLocale.Attributes(culture));
            if (color is not null) temporal.AddFirst(new XElement(Style + "text-properties", new XAttribute(Fo + "color", color)));
            return new(temporal, true, false) { Condition = condition, HasSourceBody = hasSourceBody, TemporalKind = OdsDateTimeStyleConverter.ValueKind(temporal) };
        }
        StringBuilder before = new(), after = new(), literal = before; XElement? number = null; bool percent = false;
        List<XElement>? textParts = textSection ? [] : null; bool hasAtPlaceholder = false;
        if (!textSection && code.Equals(GeneralCode, StringComparison.OrdinalIgnoreCase)) { number = new(Number + "number"); code = ""; }
        for (int index = 0; index < code.Length; index++)
        {
            char item = code[index];
            if (item == '"')
            {
                bool closed = false;
                while (++index < code.Length)
                {
                    if (code[index] == '"') { closed = true; break; }
                    if (code[index] == '\\' && ++index >= code.Length) return null;
                    literal.Append(code[index]);
                }
                if (!closed) return null;
            }
            else if (item == '\\')
            {
                if (++index >= code.Length) return null;
                literal.Append(code[index]);
            }
            else if (textSection && (item == '@' || code.AsSpan(index).StartsWith(GeneralCode, StringComparison.OrdinalIgnoreCase)))
            {
                if (literal.Length > 0) { textParts!.Add(new(Number + "text", literal.ToString())); literal.Clear(); }
                textParts!.Add(new(Number + "text-content"));
                // General只描述候选的文字内容，不自行确立省写文字上下文；真实@单独保留。
                if (item == '@') hasAtPlaceholder = true;
                else index += GeneralCode.Length - 1;
            }
            else if (!textSection && (item is '0' or '#' or '?') && OdsFractionNumberConverter.Read(code, index, NumberElement, out int fractionEnd) is XElement fraction)
            {
                if (number is not null) return null;
                number = fraction; index = fractionEnd - 1; literal = after;
            }
            else if (!textSection && (item is '0' or '#' || item == '.' && index + 1 < code.Length && code[index + 1] is '0' or '#'))
            {
                if (number is not null) return null;
                int start = index;
                while (index + 1 < code.Length && "0#.,".Contains(code[index + 1])) index++;
                string mantissa = code[start..(index + 1)];
                number = NumberElement(mantissa); if (number is null) return null;
                if (index + 1 < code.Length && code[index + 1] == 'E')
                {
                    int exponentStart = index + 1, cursor = index + 2;
                    if (cursor < code.Length && code[cursor] is '+' or '-') cursor++;
                    while (cursor < code.Length && code[cursor] == '0') cursor++;
                    number = OdsScientificNumberConverter.Convert(number, mantissa, code[exponentStart..cursor]);
                    if (number is null) return null;
                    index = cursor - 1;
                }
                literal = after;
            }
            else if (!textSection && item == '%')
            {
                if (percent) return null;
                percent = true; literal.Append('%');
            }
            else if (char.IsAsciiLetterOrDigit(item) || "[];@?*_".Contains(item) || textSection && item == '#'
                || item == ',' && (number?.Name == Number + "scientific-number" || number?.Name == Number + "fraction")) return null;
            else literal.Append(item);
        }
        // 科学数字和分数仅能位于number-style，不能静默转换为含义不明的百分比根。
        if (percent && (number?.Name == Number + "scientific-number" || number?.Name == Number + "fraction")) return null;
        XElement root = new(Number + (textSection ? "text-style" : percent ? "percentage-style" : "number-style"));
        if (culture is not null) root.Add(OdsFormatLocale.Attributes(culture));
        if (color is not null) root.Add(new XElement(Style + "text-properties", new XAttribute(Fo + "color", color)));
        if (textSection)
        {
            if (literal.Length > 0 || textParts!.Count == 0) textParts!.Add(new(Number + "text", literal.ToString()));
            root.Add(textParts);
        }
        else
        {
            if (before.Length > 0 || number is null) root.Add(new XElement(Number + "text", before.ToString()));
            if (number is not null) root.Add(number);
            if (after.Length > 0) root.Add(new XElement(Number + "text", after.ToString()));
        }
        return new(root, number is not null, percent) { Condition = condition, HasSourceBody = hasSourceBody, HasAtPlaceholder = hasAtPlaceholder };
    }

    /// <summary>区域与标准颜色只在首部消费，不允许重复声明或把未知括号指令当成货币文字。</summary>
    private static bool Preamble(ref string code, out CultureInfo? culture, out string? color, out string? condition)
    {
        culture = null; color = null; condition = null; bool hasLocale = false;
        while (code.StartsWith('['))
        {
            if (code.StartsWith("[$-", StringComparison.Ordinal))
            {
                if (hasLocale || !OdsFormatLocale.ReadPrefix(ref code, out culture)) return false;
                hasLocale = true; continue;
            }
            int end = code.IndexOf(']');
            if (end < 0) return false;
            string token = code[1..end];
            if (OdsDateTimeStyleConverter.IsElapsedToken(token)) break;
            if (Colors.TryGetValue(token, out string? parsedColor))
            {
                if (color is not null) return false;
                color = parsedColor;
            }
            else
            {
                if (condition is not null || !OdsNumericCondition.TryParse(token, out condition)) return false;
            }
            code = code[(end + 1)..];
        }
        return true;
    }

    /// <summary>转换固定/可选小数、前导零、三位分组和尾部千倍缩放；未知掩码不能部分通过。</summary>
    private static XElement? NumberElement(string code)
    {
        int scale = 0;
        while (code.EndsWith(',')) { scale++; code = code[..^1]; }
        double factor = Math.Pow(1000, scale); if (!double.IsFinite(factor)) return null;
        string[] parts = code.Split('.');
        if (parts.Length > 2 || parts.Length == 2 && parts[1].Length == 0) return null;
        string integer = parts[0], fraction = parts.Length == 2 ? parts[1] : "";
        string[] groups = integer.Split(','); bool grouping = groups.Length > 1;
        if (grouping && (groups[0].Length == 0 || groups.Skip(1).Any(group => group.Length != 3))) return null;
        string digits = integer.Replace(",", "", StringComparison.Ordinal);
        if ((digits.Length == 0 && fraction.Length == 0) || digits.Any(c => c is not ('0' or '#')) || fraction.Any(c => c is not ('0' or '#')) || digits.Contains("0#", StringComparison.Ordinal)) return null;
        XElement number = new(Number + "number", new XAttribute(Number + "min-integer-digits", digits.Count(c => c == '0')),
            new XAttribute(Number + "decimal-places", fraction.Length), new XAttribute(Number + "grouping", grouping ? "true" : "false"));
        int minimum = fraction.LastIndexOf('0') + 1;
        if (minimum < fraction.Length) number.Add(new XAttribute(Number + "min-decimal-places", minimum));
        if (scale > 0) number.Add(new XAttribute(Number + "display-factor", factor));
        return number;
    }
}

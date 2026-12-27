using System.Globalization;
using System.Text;

namespace ArtsReport.Layout;

/// <summary>把可等价表达的.NET日期模式转为Excel日期代码；不以替换大小写猜测任意格式。</summary>
internal static class DateExcelFormatResolver
{
    /// <summary>保留区域、月/分钟上下文和字面量；时区、非公历、可选小数及舍入不等价时明确文本回退。</summary>
    internal static string? ExcelFormat(string format, DateTime value, bool timeOnly = false, bool durationHours = false)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        DateTimeFormatInfo info = culture.DateTimeFormat;
        if ((!timeOnly && info.Calendar is not GregorianCalendar) || value.Year < 1900) return null;
        string? pattern = Expand(format, info);
        if (pattern is null) return null;
        List<Token>? tokens = Tokenize(pattern, info);
        if (tokens is null) return null;
        var fields = tokens.Where(token => token.Kind != '\0').ToArray();
        if (timeOnly && fields.Any(token => token.Kind is not ('H' or 'h' or 'm' or 's' or 't' or 'f'))) return null;
        if (durationHours && fields.Any(token => token.Kind == 't')) return null;
        if (value < new DateTime(1900, 3, 1) && fields.Any(token => token.Kind == 'd' && token.Text.Length >= 3)) return null;
        bool amPm = fields.Any(token => token.Kind == 't');
        if ((!durationHours && fields.Any(token => token.Kind == 'h') && !amPm) || (fields.Any(token => token.Kind == 'H') && amPm)) return null;
        // Excel按显示精度舍入，.NET日期按字段截取；有未显示低位时不能声称两者等价。
        int precision = fields.Where(token => token.Kind == 'f').Select(token => token.Text.Length).DefaultIfEmpty(0).Max();
        if (precision > 3) return null;
        if (precision > 0 && value.Ticks % (long)Math.Pow(10, 7 - precision) != 0) return null;
        if (precision == 0 && fields.Any(token => token.Kind == 's') && value.Ticks % TimeSpan.TicksPerSecond != 0) return null;
        if (!fields.Any(token => token.Kind is 's' or 'f') && fields.Any(token => token.Kind == 'm') && value.Ticks % TimeSpan.TicksPerMinute != 0) return null;
        if (!fields.Any(token => token.Kind is 'm' or 's' or 'f') && fields.Any(token => token.Kind is 'h' or 'H') && value.Ticks % TimeSpan.TicksPerHour != 0) return null;
        CultureInfo locale = culture.Equals(CultureInfo.InvariantCulture) ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo(culture.Name);
        if (amPm && (info.AMDesignator != "AM" || info.PMDesignator != "PM")) return null;
        if (fields.Any(token => token.Kind == 'M' && token.Text.Length >= 3)
            && (!info.MonthNames.SequenceEqual(locale.DateTimeFormat.MonthNames) || !info.AbbreviatedMonthNames.SequenceEqual(locale.DateTimeFormat.AbbreviatedMonthNames)
                || !info.MonthGenitiveNames.SequenceEqual(locale.DateTimeFormat.MonthGenitiveNames) || !info.AbbreviatedMonthGenitiveNames.SequenceEqual(locale.DateTimeFormat.AbbreviatedMonthGenitiveNames))) return null;
        if (fields.Any(token => token.Kind == 'd' && token.Text.Length >= 3)
            && (!info.DayNames.SequenceEqual(locale.DateTimeFormat.DayNames) || !info.AbbreviatedDayNames.SequenceEqual(locale.DateTimeFormat.AbbreviatedDayNames))) return null;
        StringBuilder output = new($"[$-{locale.LCID:X}]");
        int fieldIndex = 0;
        for (int index = 0; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Kind == '\0')
            {
                output.Append(token.Text == "." && index + 1 < tokens.Count && tokens[index + 1].Kind == 'f' ? "." : Literal(token.Text));
                continue;
            }
            char before = fieldIndex > 0 ? fields[fieldIndex - 1].Kind : '\0';
            char after = fieldIndex + 1 < fields.Length ? fields[fieldIndex + 1].Kind : '\0';
            fieldIndex++;
            int count = token.Text.Length;
            string? code = token.Kind switch
            {
                'y' when count is 2 => "yy",
                'y' when count is 3 or 4 => "yyyy",
                'M' when count is >= 1 and <= 4 && before is not ('h' or 'H') && after != 's' => new string('m', count),
                'm' when count is 1 or 2 && (before is 'h' or 'H' || after == 's') => new string('m', count),
                'd' when count is >= 1 and <= 4 => token.Text,
                'H' or 'h' when count is 1 or 2 => new string('h', count),
                's' when count is 1 or 2 => token.Text,
                't' when count == 2 => "AM/PM",
                't' when count == 1 => "A/P",
                'f' when count is >= 1 and <= 3 && index >= 2 && tokens[index - 1] is { Kind: '\0', Text: "." } && tokens[index - 2].Kind == 's' => new string('0', count),
                _ => null,
            };
            if (code is null) return null;
            output.Append(code);
        }
        return output.ToString();
    }

    /// <summary>标准日期格式先展开实际区域模式；需要UTC或时区语义的标准码不冒充钟表格式。</summary>
    private static string? Expand(string format, DateTimeFormatInfo info)
        => format.Length != 1 && format.Length > 0 ? format : (format.Length == 0 ? 'G' : format[0]) switch
        {
            'd' => info.ShortDatePattern, 'D' => info.LongDatePattern, 't' => info.ShortTimePattern, 'T' => info.LongTimePattern,
            'g' => info.ShortDatePattern + " " + info.ShortTimePattern, 'G' => info.ShortDatePattern + " " + info.LongTimePattern,
            'f' => info.LongDatePattern + " " + info.ShortTimePattern, 'F' => info.FullDateTimePattern,
            'M' or 'm' => info.MonthDayPattern, 'Y' or 'y' => info.YearMonthPattern,
            's' => "yyyy-MM-dd'T'HH:mm:ss", _ => null,
        };

    /// <summary>按.NET自定义格式分离字段及字面量，保留引号/转义/区域分隔符的真实意义。</summary>
    private static List<Token>? Tokenize(string pattern, DateTimeFormatInfo info)
    {
        List<Token> tokens = [];
        for (int index = 0; index < pattern.Length; index++)
        {
            char item = pattern[index];
            if (item is '\'' or '"')
            {
                StringBuilder literal = new(); char quote = item; bool closed = false;
                while (++index < pattern.Length)
                {
                    if (pattern[index] == quote) { closed = true; break; }
                    if (pattern[index] == '\\' && ++index >= pattern.Length) return null;
                    literal.Append(pattern[index]);
                }
                if (!closed) return null;
                tokens.Add(new('\0', literal.ToString()));
            }
            else if (item == '\\')
            {
                if (++index >= pattern.Length) return null;
                tokens.Add(new('\0', pattern[index].ToString()));
            }
            else if (item == '%')
            {
                if (++index >= pattern.Length || pattern[index] == '%') return null;
                tokens.Add(new(pattern[index], pattern[index].ToString()));
            }
            else if ("yMdHhmstfgFzK".Contains(item, StringComparison.Ordinal))
            {
                int start = index;
                while (index + 1 < pattern.Length && pattern[index + 1] == item) index++;
                tokens.Add(new(item, pattern[start..(index + 1)]));
            }
            else tokens.Add(new('\0', item == '/' ? info.DateSeparator : item == ':' ? info.TimeSeparator : item.ToString()));
        }
        return tokens;
    }

    /// <summary>引用Excel字面量，避免分号、引号或反斜杠改变格式结构。</summary>
    private static string Literal(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    private readonly record struct Token(char Kind, string Text);
}

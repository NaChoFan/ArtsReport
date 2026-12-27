using System.Globalization;
using System.Text;
using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>把布局已经生成的Excel日期/钟表/累计格式转换为ODF字段；不解析.NET显示格式或重算数据。</summary>
internal static class OdsDateTimeStyleConverter
{
    /// <summary>只转换可等价表示的单段字段；未知、畸形及不等价语法留给统一的明确拒绝入口。</summary>
    /// <param name="format">准备布局中的Excel格式代码，可带区域前缀。</param>
    /// <returns>无名称的原生数据样式；不支持时返回null。</returns>
    internal static XElement? Convert(string format)
    {
        if (!OdsFormatLocale.ReadPrefix(ref format, out CultureInfo? culture)) return null;
        List<OdsDateTimeToken>? tokens = Tokenize(format);
        if (tokens is null) return null;
        ResolveMinutes(tokens);
        bool date = tokens.Any(token => token.Kind is 'y' or 'm' or 'd');
        bool amPm = tokens.Any(token => token.Kind == 'a');
        OdsDateTimeToken[] fields = tokens.Where(token => Rank(token.Kind) != 0).ToArray();
        OdsDateTimeToken[] elapsed = fields.Where(token => char.IsUpper(token.Kind)).ToArray();
        if ((fields.Length == 0 && !date && !amPm) || elapsed.Length > 1 || (elapsed.Length > 0 && (date || amPm))) return null;
        // ODF 1.3正文16.29.19限制各时间字段最多一个；RNG的通用重复规则不足以校验这一语义。
        if (!date && tokens.Where(token => Rank(token.Kind) != 0 || token.Kind == 'a').GroupBy(token => Rank(token.Kind)).Any(group => group.Count() > 1)) return null;
        if (elapsed.Length == 1 && fields.Any(token => token != elapsed[0] && Rank(token.Kind) >= Rank(elapsed[0].Kind))) return null;
        XElement style = new(Number + (date ? "date-style" : "time-style"), new XAttribute(Number + "format-source", "fixed"));
        if (!date) style.Add(new XAttribute(Number + "truncate-on-overflow", elapsed.Length == 0 ? "true" : "false"));
        if (culture is not null) style.Add(OdsFormatLocale.Attributes(culture));
        StringBuilder literal = new();
        for (int index = 0; index < tokens.Count; index++)
        {
            OdsDateTimeToken token = tokens[index];
            if (token.Kind is 'l' or '.') { literal.Append(token.Text); continue; }
            if (literal.Length > 0) { style.Add(new XElement(Number + "text", literal.ToString())); literal.Clear(); }
            XElement? element = Field(token);
            if (element is null) return null;
            if (token.Kind is 's' or 'S' && index + 2 < tokens.Count && tokens[index + 1].Kind == '.' && tokens[index + 2].Kind == '0')
            {
                int digits = tokens[index + 2].Text.Length;
                if (digits > 3) return null;
                element.Add(new XAttribute(Number + "decimal-places", digits)); index += 2;
            }
            style.Add(element);
        }
        if (literal.Length > 0) style.Add(new XElement(Number + "text", literal.ToString()));
        return style;
    }

    /// <summary>分离引号、反斜杠、普通与累计字段；数字占位只暂留供秒小数消费，分段/其他指令不作普通文字。</summary>
    private static List<OdsDateTimeToken>? Tokenize(string format)
    {
        List<OdsDateTimeToken> tokens = [];
        for (int index = 0; index < format.Length; index++)
        {
            char current = format[index];
            if (current == '"')
            {
                StringBuilder literal = new(); bool closed = false;
                while (++index < format.Length)
                {
                    if (format[index] == '"') { closed = true; break; }
                    if (format[index] == '\\' && ++index >= format.Length) return null;
                    literal.Append(format[index]);
                }
                if (!closed) return null;
                tokens.Add(new('l', literal.ToString()));
            }
            else if (current == '\\')
            {
                if (++index >= format.Length) return null;
                tokens.Add(new('l', format[index].ToString()));
            }
            else if (format.AsSpan(index).StartsWith("AM/PM", StringComparison.Ordinal))
            { tokens.Add(new('a', "AM/PM")); index += 4; }
            else if (current == '[')
            {
                int end = format.IndexOf(']', index + 1);
                if (end < 0) return null;
                string value = format[(index + 1)..end].ToLowerInvariant();
                if (!IsElapsedToken(value)) return null;
                tokens.Add(new(char.ToUpperInvariant(value[0]), value)); index = end;
            }
            else if ("ymdhs0".Contains(char.ToLowerInvariant(current)))
            {
                int start = index;
                while (index + 1 < format.Length && char.ToLowerInvariant(format[index + 1]) == char.ToLowerInvariant(current)) index++;
                tokens.Add(new(char.ToLowerInvariant(current), format[start..(index + 1)]));
            }
            else if (current == '.') tokens.Add(new('.', "."));
            else if (char.IsAsciiLetterOrDigit(current) || ";[]#?@%*_".Contains(current)) return null;
            else tokens.Add(new('l', current.ToString()));
        }
        return tokens;
    }

    /// <summary>Excel的m/mm只有紧邻时间字段时表示分钟；引号/分隔符不参与字段相邻关系。</summary>
    private static void ResolveMinutes(List<OdsDateTimeToken> tokens)
    {
        int[] fields = Enumerable.Range(0, tokens.Count).Where(index => "ymdhsHMSa".Contains(tokens[index].Kind)).ToArray();
        for (int position = 0; position < fields.Length; position++)
        {
            int index = fields[position]; OdsDateTimeToken token = tokens[index];
            char before = position == 0 ? '\0' : tokens[fields[position - 1]].Kind;
            char after = position + 1 == fields.Length ? '\0' : tokens[fields[position + 1]].Kind;
            if (token.Kind == 'm' && token.Text.Length <= 2 && (before is 'h' or 'H' || after is 's' or 'S'))
                tokens[index] = token with { Kind = 'n' };
        }
    }

    /// <summary>按Excel重复数量转换字段，月份文字与星期单独输出；不支持缩写设计符和五位月份首字母。</summary>
    private static XElement? Field(OdsDateTimeToken token)
    {
        int count = token.Text.Length;
        string? name = token.Kind switch
        {
            'y' when count is 2 or 4 => "year", 'm' when count <= 4 => "month",
            'd' when count <= 4 => count <= 2 ? "day" : "day-of-week",
            'h' or 'H' when count <= 2 => "hours", 'n' or 'M' when count <= 2 => "minutes",
            's' or 'S' when count <= 2 => "seconds", 'a' => "am-pm", _ => null
        };
        if (name is null) return null;
        XElement field = new(Number + name);
        if (token.Kind == 'a') return field;
        string size = token.Kind switch { 'y' => count == 4 ? "long" : "short", 'm' or 'd' => count is 2 or 4 ? "long" : "short", _ => count == 2 ? "long" : "short" };
        field.Add(new XAttribute(Number + "style", size));
        if (token.Kind == 'm') field.Add(new XAttribute(Number + "textual", count >= 3 ? "true" : "false"));
        if (token.Kind is 'y' or 'm' or 'd') field.Add(new XAttribute(Number + "calendar", "gregorian"));
        return field;
    }

    /// <summary>最高累计字段决定ODF扩展范围；日期/月字段不参加时长单位比较。</summary>
    private static int Rank(char kind) => kind switch { 'h' or 'H' => 3, 'n' or 'M' => 2, 's' or 'S' => 1, _ => 0 };

    /// <summary>统一判断累计字段正文，供首部解析在[h]/[m]/[s]处停止，不将其误当颜色或比较。</summary>
    /// <param name="value">不含方括号的字段。</param>
    /// <returns>是否为一/二位同类小时、分钟或秒。</returns>
    internal static bool IsElapsedToken(string value) => value.Length is 1 or 2 && "hms".Contains(char.ToLowerInvariant(value[0]))
        && value.All(character => char.ToLowerInvariant(character) == char.ToLowerInvariant(value[0]));

    /// <summary>按已验证原生字段判定值编码，单段快速入口与完整多段解析共用。</summary>
    /// <param name="style">本转换器生成的日期或时间数据定义。</param>
    /// <returns>时间、日期或含星期日期语义。</returns>
    internal static OdsTemporalValueKind ValueKind(XElement style) => style.Name == Number + "time-style" ? OdsTemporalValueKind.Time
        : style.Element(Number + "day-of-week") is not null ? OdsTemporalValueKind.DateWithWeekday : OdsTemporalValueKind.Date;
}

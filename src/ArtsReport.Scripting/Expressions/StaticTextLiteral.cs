using System.Text;

namespace ArtsReport.Scripting.Expressions;

/// <summary>无动态代码时，基础表达式与只读规则共用的文本常量读取器。只解码字面量，不求值其中的字段或表达式。</summary>
internal static class StaticTextLiteral
{
    /// <summary>读取独立的字符串或单字符表达式。原始字符串只在表达式中识别，不扩展静态规则的语法。</summary>
    /// <param name="text">已去除表达式外壳和两端空白的文本。</param>
    /// <param name="value">保留普通字符串和单个 UTF-16 字符的类型区别。</param>
    /// <returns>仅在整段为一个完整字面量时返回真。</returns>
    internal static bool TryParse(string text, out object? value)
    {
        value = null;
        if (text.StartsWith("\"\"\"", StringComparison.Ordinal))
        {
            value = ReadRaw(text);
            return value is not null;
        }

        int index = 0;
        if (!TryRead(text, ref index, out string literal) || !SkipTrivia(text, ref index) || index != text.Length) return false;
        value = text[0] == '\'' ? literal[0] : literal;
        return true;
    }

    /// <summary>从引号或逐字字符串前缀开始读取普通常量，拒绝插值、非法转义与未闭合片段。</summary>
    /// <param name="text">原始表达式或规则声明。</param>
    /// <param name="index">读取起点。仅成功时推进至闭合引号之后。</param>
    /// <param name="value">按 C# 转义还原的正文，失败时为空串。</param>
    /// <returns>是否读到完整的字符串或字符。</returns>
    internal static bool TryRead(string text, ref int index, out string value)
    {
        value = "";
        bool verbatim = text.AsSpan(index).StartsWith("@\"", StringComparison.Ordinal);
        int position = verbatim ? index + 1 : index;
        if (position >= text.Length || text[position] is not ('"' or '\'')) return false;
        char quote = text[position++];
        StringBuilder result = new();
        while (position < text.Length)
        {
            char character = text[position++];
            if (character == quote)
            {
                if (verbatim && position < text.Length && text[position] == '"')
                {
                    result.Append('"');
                    position++;
                    continue;
                }
                if (quote == '\'' && result.Length != 1) return false;
                index = position;
                value = result.ToString();
                return true;
            }
            if (!verbatim && IsNewLine(character)) return false;
            if (!verbatim && character == '\\')
            {
                if (!AppendEscape(text, ref position, result)) return false;
            }
            else result.Append(character);
        }
        return false;
    }

    /// <summary>解码标准转义、1 至 4 位十六进制转义与定长 Unicode 转义，拒绝越界码点。</summary>
    /// <param name="text">常量所在的原文。</param>
    /// <param name="index">反斜杠之后的游标，成功时推进至转义结束。</param>
    /// <param name="result">接收解码结果的当前常量缓冲区。</param>
    /// <returns>转义类型和长度均有效时为真。</returns>
    private static bool AppendEscape(string text, ref int index, StringBuilder result)
    {
        if (index >= text.Length) return false;
        char escape = text[index++];
        int simple = "'\"\\0abefnrtv".IndexOf(escape);
        if (simple >= 0)
        {
            result.Append("'\"\\\0\a\b\u001b\f\n\r\t\v"[simple]);
            return true;
        }
        if (escape is not ('u' or 'U' or 'x')) return false;
        int start = index;
        int width = escape == 'U' ? 8 : 4;
        while (index < text.Length && index - start < width && char.IsAsciiHexDigit(text[index])) index++;
        if (index == start || (escape != 'x' && index - start != width)) return false;
        int code = int.Parse(text.AsSpan(start, index - start), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture);
        if ((uint)code > 0x10ffff) return false;
        if (code <= char.MaxValue) result.Append((char)code);
        else result.Append(char.ConvertFromUtf32(code));
        return true;
    }

    /// <summary>按开头引号数量匹配原始字符串，多行内容以结束分隔符前的空白为缩进基准。</summary>
    /// <param name="text">以至少三个双引号开头的整段表达式。</param>
    /// <returns>保留实际换行符的正文，分隔符或缩进无效时为空引用。</returns>
    private static string? ReadRaw(string text)
    {
        int quotes = 3;
        while (quotes < text.Length && text[quotes] == '"') quotes++;
        int end = text.IndexOf(text[..quotes], quotes, StringComparison.Ordinal);
        if (end <= quotes || text[end - 1] == '"') return null;
        int tail = end + quotes;
        if (!SkipTrivia(text, ref tail) || tail != text.Length) return null;

        int first = quotes;
        while (first < end && char.IsWhiteSpace(text[first]) && !IsNewLine(text[first])) first++;
        if (first == end || !IsNewLine(text[first]))
            return text.AsSpan(quotes, end - quotes).IndexOfAny("\r\n\u0085\u2028\u2029") < 0 ? text[quotes..end] : null;

        int last = end;
        while (last > first && char.IsWhiteSpace(text[last - 1]) && !IsNewLine(text[last - 1])) last--;
        if (last == first || !IsNewLine(text[last - 1])) return null;
        int bodyStart = first + (text[first] == '\r' && text[first + 1] == '\n' ? 2 : 1);
        int bodyEnd = last - (text[last - 1] == '\n' && text[last - 2] == '\r' ? 2 : 1);
        if (bodyEnd < bodyStart) return null;
        ReadOnlySpan<char> indent = text.AsSpan(last, end - last);
        StringBuilder result = new();
        for (int i = bodyStart; i <= bodyEnd;)
        {
            int line = i;
            while (i < bodyEnd && !IsNewLine(text[i])) i++;
            ReadOnlySpan<char> content = text.AsSpan(line, i - line);
            if (content.StartsWith(indent, StringComparison.Ordinal)) result.Append(content[indent.Length..]);
            else if (!indent.StartsWith(content, StringComparison.Ordinal)) return null;
            if (i == bodyEnd) break;
            result.Append(text[i++]);
            if (text[i - 1] == '\r' && text[i] == '\n') result.Append(text[i++]);
        }
        return result.ToString();
    }

    /// <summary>跳过常量或规则记号之间的空白和注释，不截断字符串中的斜杠或井号。</summary>
    /// <param name="text">原文。</param>
    /// <param name="index">空白起点，成功后为下一记号或末尾。</param>
    /// <returns>遇到未闭合的块注释时返回假。</returns>
    internal static bool SkipTrivia(string text, ref int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]) || text[index] == '\ufeff') index++;
            else if (text.AsSpan(index).StartsWith("//", StringComparison.Ordinal))
            {
                index += 2;
                while (index < text.Length && !IsNewLine(text[index])) index++;
            }
            else if (text.AsSpan(index).StartsWith("/*", StringComparison.Ordinal))
            {
                int close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0) return false;
                index = close + 2;
            }
            else break;
        }
        return true;
    }

    /// <summary>识别 C# 单行注释及普通字符串的所有换行边界。</summary>
    /// <param name="character">当前位置的单个字符。</param>
    /// <returns>遇到回车、换行或 Unicode 换行符时为真。</returns>
    private static bool IsNewLine(char character) => character is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029';
}

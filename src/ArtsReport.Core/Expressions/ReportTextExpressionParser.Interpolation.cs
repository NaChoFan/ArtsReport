using System.Text;

namespace ArtsReport.Core;

public static partial class ReportTextExpressionParser
{
    /// <summary>识别两种逐字插值前缀及多美元原始插值前缀；静态报表文字不走该入口。</summary>
    private static (int Dollars, bool Verbatim) GetInterpolationPrefix(string text, int quote)
    {
        int cursor = quote - 1;
        bool verbatim = cursor >= 0 && text[cursor] == '@';
        if (verbatim) cursor--;
        int dollars = 0;
        while (cursor >= 0 && text[cursor] == '$') { dollars++; cursor--; }
        if (cursor >= 0 && text[cursor] == '@') verbatim = true;
        return (dollars, verbatim);
    }

    /// <summary>同一扫描器提供字符串结束与可改写孔范围，不把孔内字符串结束误当外层结束。</summary>
    private static int ReadInterpolated(string text, int quote, List<(int Start, int Length)>? holes, int depth = 0)
    {
        // 超深合成输入保留为未闭合保护区，避免递归耗尽进程栈；不会部分改写内部字段。
        if (depth > 128) return -1;
        var prefix = GetInterpolationPrefix(text, quote);
        int quotes = CountRun(text, quote, '\"');
        bool raw = !prefix.Verbatim && quotes >= 3;
        int delimiter = raw ? quotes : 1;
        int braces = raw ? prefix.Dollars : 1;
        int cursor = quote + delimiter;
        while (cursor < text.Length)
        {
            if (text[cursor] == '\"')
            {
                int run = CountRun(text, cursor, '\"');
                if (raw && run >= delimiter) return cursor + delimiter;
                if (!raw)
                {
                    if (prefix.Verbatim && run >= 2) { cursor += 2; continue; }
                    return cursor + 1;
                }
                cursor += run; continue;
            }
            if (!raw && !prefix.Verbatim && text[cursor] == '\\') { cursor += 2; continue; }
            if (text[cursor] != '{') { cursor++; continue; }
            int count = CountRun(text, cursor, '{');
            if (!raw && count >= 2) { cursor += 2; continue; }
            if (count < braces) { cursor += count; continue; }
            // 原始插值的较长开括号串按由内向外分组：左侧剩余括号属于文字。
            int start = cursor + count;
            int end = ReadInterpolationHole(text, start, (braces, depth + 1), out int codeEnd);
            if (end < 0) return -1;
            holes?.Add((start, codeEnd - start));
            cursor = end;
        }
        return -1;
    }

    /// <summary>平衡孔内对象/模式/括号，顶层冒号之后属于显示格式而不是可改写代码。</summary>
    private static int ReadInterpolationHole(string text, int cursor, (int Braces, int Depth) boundary, out int codeEnd)
    {
        int curly = 0, round = 0, square = 0;
        codeEnd = -1;
        while (cursor < text.Length)
        {
            if (codeEnd >= 0)
            {
                if (text[cursor] == '}' && CountRun(text, cursor, '}') >= boundary.Braces) return cursor + boundary.Braces;
                cursor++; continue;
            }
            int end = SkipProtected(text, cursor, boundary.Depth);
            if (end != cursor) { if (end < 0) return -1; cursor = end; continue; }
            char current = text[cursor];
            if (current == '}' && curly == 0)
            {
                if (CountRun(text, cursor, '}') < boundary.Braces) return -1;
                codeEnd = cursor;
                return cursor + boundary.Braces;
            }
            switch (current)
            {
                case '{': curly++; break;
                case '}': curly--; break;
                case '(': round++; break;
                case ')': round--; break;
                case '[': square++; break;
                case ']': square--; break;
                case ':' when curly == 0 && round == 0 && square == 0:
                    // global::Type等别名限定不是插值格式起点。
                    if ((cursor == 0 || text[cursor - 1] != ':') && (cursor + 1 >= text.Length || text[cursor + 1] != ':')) codeEnd = cursor;
                    break;
            }
            cursor++;
        }
        return -1;
    }

    /// <summary>字面量与格式后缀逐字保留，只递归处理每个孔的表达式及对齐参数。</summary>
    private static string RewriteInterpolated(string text, int quote, int end, Func<string, string> rewrite)
    {
        List<(int Start, int Length)> holes = [];
        if (ReadInterpolated(text, quote, holes) != end) return text[quote..end];
        StringBuilder result = new(end - quote);
        int cursor = quote;
        foreach (var hole in holes)
        {
            result.Append(text, cursor, hole.Start - cursor);
            result.Append(RewriteCode(text.Substring(hole.Start, hole.Length), rewrite));
            cursor = hole.Start + hole.Length;
        }
        return result.Append(text, cursor, end - cursor).ToString();
    }

    /// <summary>读取同字符连续数量，用于原始字符串分隔符与多美元插值括号。</summary>
    private static int CountRun(string text, int cursor, char value)
    {
        int end = cursor;
        while (end < text.Length && text[end] == value) end++;
        return end - cursor;
    }
}

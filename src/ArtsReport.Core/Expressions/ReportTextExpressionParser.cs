using System.Text;

namespace ArtsReport.Core;

/// <summary>文本中一个完整的最外层表达式；位置包含分隔符，正文不包含分隔符。</summary>
public sealed class ReportTextExpression
{
    internal ReportTextExpression(int index, int length, string innerText)
    { Index = index; Length = length; InnerText = innerText; }

    /// <summary>获取表达式在原文中的起始字符位置。</summary>
    public int Index { get; }
    /// <summary>获取表达式连同起止分隔符的字符长度。</summary>
    public int Length { get; }
    /// <summary>获取保留嵌套括号、换行和字符串的表达式正文。</summary>
    public string InnerText { get; }
}

/// <summary>共享文本表达式分段规则，只识别边界，不执行脚本或改写数据字段。</summary>
public static partial class ReportTextExpressionParser
{
    /// <summary>解析TextObject的逗号分隔表达式边界；无效配置沿用历史运行时规则回退为方括号。</summary>
    /// <param name="brackets">例如[,]、{,}或&lt;%,%&gt;；不自动裁剪有效边界中的空格。</param>
    /// <returns>非空的起始/结束边界，不执行表达式或修改配置。</returns>
    public static (string Open, string Close) ResolveDelimiters(string? brackets)
    {
        if (string.IsNullOrWhiteSpace(brackets)) return ("[", "]");
        int separator = brackets.IndexOf(',');
        return separator <= 0 || separator >= brackets.Length - 1
            ? ("[", "]") : (brackets[..separator], brackets[(separator + 1)..]);
    }

    /// <summary>查找完整的最外层表达式；嵌套分隔符只在代码区配对，字符串/字符/C#注释使用共享保护规则。未闭合尾部保留为原文，不求值内部片段。</summary>
    /// <param name="text">待解析原文，静态部分的引号不影响后续表达式。</param>
    /// <param name="open">非空起始分隔符，可以是多个字符。</param>
    /// <param name="close">非空结束分隔符；与起始相同时按成对非嵌套分隔符处理。</param>
    /// <returns>按原文顺序排列、不重叠的最外层表达式。</returns>
    public static IReadOnlyList<ReportTextExpression> Find(string text, string open = "[", string close = "]")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrEmpty(open);
        ArgumentException.ThrowIfNullOrEmpty(close);
        List<ReportTextExpression> result = [];
        int cursor = 0;
        while (cursor < text.Length)
        {
            int start = text.IndexOf(open, cursor, StringComparison.Ordinal);
            if (start < 0) break;
            int end = FindEnd(text, start + open.Length, open, close);
            if (end < 0) break;
            result.Add(new(start, end - start, text[(start + open.Length)..(end - close.Length)]));
            cursor = end;
        }
        return result;
    }

    /// <summary>只替换完整的最外层表达式，每个回调恰好调用一次；静态原文和未闭合尾部不变。</summary>
    public static string Replace(string text, string open, string close, Func<ReportTextExpression, string> replace)
    {
        ArgumentNullException.ThrowIfNull(replace);
        var expressions = Find(text, open, close);
        if (expressions.Count == 0) return text;
        StringBuilder result = new(text.Length);
        int cursor = 0;
        foreach (var expression in expressions)
        {
            result.Append(text, cursor, expression.Index - cursor);
            result.Append(replace(expression));
            cursor = expression.Index + expression.Length;
        }
        return result.Append(text, cursor, text.Length - cursor).ToString();
    }

    /// <summary>只改写代码及插值孔的表达式，保留字面量、注释和孔的格式后缀。未闭合保护片段保留至末尾；不是完整C#语法验证器。</summary>
    /// <param name="text">表达式代码，不是包含静态文字的报表正文。</param>
    /// <param name="rewrite">对每段非字面量/注释代码调用的改写函数。</param>
    /// <returns>改写代码与未修改保护片段拼接后的完整表达式。</returns>
    public static string RewriteCode(string text, Func<string, string> rewrite)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(rewrite);
        StringBuilder result = new(text.Length);
        int start = 0;
        int cursor = 0;
        while (cursor < text.Length)
        {
            int end = SkipProtected(text, cursor);
            if (end == cursor) { cursor++; continue; }
            if (cursor > start) result.Append(rewrite(text[start..cursor]));
            int quote = FindQuoteStart(text, cursor);
            if (end > cursor && quote >= 0 && text[quote] == '\"' && GetInterpolationPrefix(text, quote).Dollars > 0)
            {
                result.Append(text, cursor, quote - cursor);
                result.Append(RewriteInterpolated(text, quote, end, rewrite));
            }
            else
            {
                end = end < 0 ? text.Length : end;
                result.Append(text, cursor, end - cursor);
            }
            start = cursor = end;
        }
        if (start < text.Length) result.Append(rewrite(text[start..]));
        return result.ToString();
    }

    /// <summary>从已确认的开括号之后线性配对；字符串中的括号不属于文本边界。</summary>
    private static int FindEnd(string text, int cursor, string open, string close)
    {
        int depth = 1;
        while (cursor < text.Length)
        {
            int protectedEnd = SkipProtected(text, cursor);
            if (protectedEnd != cursor)
            {
                cursor = protectedEnd;
                if (cursor < 0) return -1;
                continue;
            }
            if (text.AsSpan(cursor).StartsWith(close, StringComparison.Ordinal))
            {
                cursor += close.Length;
                if (--depth == 0) return cursor;
                continue;
            }
            if (text.AsSpan(cursor).StartsWith(open, StringComparison.Ordinal))
            { depth++; cursor += open.Length; continue; }
            cursor++;
        }
        return -1;
    }

    /// <summary>逐字字符串通过双引号转义，普通字符串/字符通过反斜杠转义；不把未闭合字面量当成完整表达式。</summary>
    private static int SkipQuoted(string text, int cursor, int depth = 0)
    {
        char quote = text[cursor];
        if (quote == '\"' && GetInterpolationPrefix(text, cursor).Dollars > 0)
            return ReadInterpolated(text, cursor, null, depth);
        bool verbatim = quote == '\"' && cursor > 0 && text[cursor - 1] == '@';
        if (quote == '\"' && !verbatim)
        {
            int quotes = 1;
            while (cursor + quotes < text.Length && text[cursor + quotes] == quote) quotes++;
            if (quotes >= 3)
            {
                // 原始字符串以相同数量的连续双引号闭合，内部反斜杠不转义引号。
                int end = text.IndexOf(new string(quote, quotes), cursor + quotes, StringComparison.Ordinal);
                return end < 0 ? -1 : end + quotes;
            }
        }
        cursor++;
        while (cursor < text.Length)
        {
            if (!verbatim && text[cursor] == '\\') { cursor += 2; continue; }
            if (text[cursor] == quote)
            {
                if (verbatim && cursor + 1 < text.Length && text[cursor + 1] == quote) { cursor += 2; continue; }
                return cursor + 1;
            }
            cursor++;
        }
        return -1;
    }

    /// <summary>边界识别与代码改写共用保护区扫描；返回原位置表示普通代码，-1表示未闭合。</summary>
    private static int SkipProtected(string text, int cursor, int depth = 0)
    {
        int quote = FindQuoteStart(text, cursor);
        if (quote >= 0) return SkipQuoted(text, quote, depth);
        if (text[cursor] != '/' || cursor + 1 >= text.Length) return cursor;
        if (text[cursor + 1] == '*')
        {
            int end = text.IndexOf("*/", cursor + 2, StringComparison.Ordinal);
            return end < 0 ? -1 : end + 2;
        }
        if (text[cursor + 1] != '/') return cursor;
        int lineEnd = cursor + 2;
        while (lineEnd < text.Length && text[lineEnd] is not ('\r' or '\n')) lineEnd++;
        return lineEnd;
    }

    /// <summary>字面量前缀也属于保护区，不能把$或@交给代码改写回调。</summary>
    private static int FindQuoteStart(string text, int cursor)
    {
        if (text[cursor] is '\"' or '\'') return cursor;
        if (text[cursor] is not ('$' or '@')) return -1;
        int quote = cursor;
        while (quote < text.Length && text[quote] is '$' or '@') quote++;
        return quote < text.Length && text[quote] == '\"' ? quote : -1;
    }
}

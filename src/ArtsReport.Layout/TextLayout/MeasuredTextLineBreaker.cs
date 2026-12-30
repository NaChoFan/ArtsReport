using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>按调用方的真实字体度量生成文本行，完整保留Unicode文本元素与显式空行。</summary>
public static class MeasuredTextLineBreaker
{
    /// <summary>按完整文本元素或空白分词边界裁剪水平溢出，省略号参与整串度量。</summary>
    /// <param name="text">单行原始文字。</param>
    /// <param name="maximumWidth">调用方坐标单位中的可用宽度。</param>
    /// <param name="trimming">裁剪模式；None保持原文，由输出端裁剪绘制区域。</param>
    /// <param name="measure">相同坐标单位的整串测量函数。</param>
    /// <returns>可绘制的完整文本元素前缀；省略号也放不下时返回空串。</returns>
    public static string TrimLine(string text, double maximumWidth, TextTrimming trimming, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        if (trimming == TextTrimming.None || text.Length == 0) return text;
        if (maximumWidth <= 0) return string.Empty;
        if (measure(text) <= maximumWidth) return text;
        bool ellipsis = trimming is TextTrimming.EllipsisCharacter or TextTrimming.EllipsisWord;
        bool wholeWord = trimming is TextTrimming.Word or TextTrimming.EllipsisWord;
        string suffix = ellipsis ? "…" : string.Empty;
        if (ellipsis && measure(suffix) > maximumWidth) return string.Empty;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        // 从最长前缀回退，测量完整候选串；连字和字偶距使简单累加或二分宽度不可靠。
        for (int index = starts.Length - 1; index > 0; index--)
        {
            int end = starts[index];
            if (wholeWord && !char.IsWhiteSpace(text[end]) && !char.IsWhiteSpace(text[end - 1])) continue;
            string prefix = wholeWord ? text[..end].TrimEnd() : text[..end];
            if (measure(prefix + suffix) <= maximumWidth) return prefix + suffix;
        }
        return suffix;
    }

    /// <summary>规范CRLF和独立CR为换行边界，保留连续及末尾空行。</summary>
    /// <param name="text">原始文字。</param>
    /// <returns>显式文本行，空文字也保留一行。</returns>
    public static string[] SplitLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
    }

    /// <summary>识别因宽度不足自动折行的行尾，供各输出端只对段落中间的视觉行做两端对齐。</summary>
    /// <param name="text">保留原换行符的完整文字。</param>
    /// <param name="lines">逐行保留原始字符的度量结果，显式换行符不包含在行内。</param>
    /// <returns>每行是否以自动折行结束。已经剪裁或与原文不符的行快照不做推断。</returns>
    public static bool[] GetSoftLineBreaks(string text, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(lines);
        bool[] breaks = new bool[lines.Count];
        int position = 0;
        for (int index = 0; index < lines.Count; index++)
        {
            string line = lines[index];
            if (!text.AsSpan(position).StartsWith(line, StringComparison.Ordinal)) return new bool[lines.Count];
            position += line.Length;
            if (position == text.Length) continue;
            if (text[position] == '\r')
            {
                position++;
                if (position < text.Length && text[position] == '\n') position++;
            }
            else if (text[position] == '\n') position++;
            else breaks[index] = line.Length > 0 && index + 1 < lines.Count;
        }
        return position == text.Length ? breaks : new bool[lines.Count];
    }

    /// <summary>先保留显式换行，再按实际测量宽度折行；关闭折行时仅规范换行。</summary>
    /// <param name="text">原始文字。</param>
    /// <param name="maximumWidth">调用方坐标单位中的可用宽度。</param>
    /// <param name="measure">相同坐标单位的整串测量函数。</param>
    /// <param name="wordWrap">是否自动折行。</param>
    /// <returns>按原顺序保留空行的视觉行。</returns>
    public static IReadOnlyList<string> BreakLines(string text, double maximumWidth, Func<string, double> measure, bool wordWrap)
    {
        ArgumentNullException.ThrowIfNull(measure);
        string[] explicitLines = SplitLines(text);
        return wordWrap ? explicitLines.SelectMany(line => WrapLine(line, maximumWidth, measure)).ToArray() : explicitLines;
    }

    /// <summary>按完整文本元素折一行；超宽单元素整体保留供输出端裁剪，非正宽度不拆行。</summary>
    /// <param name="text">不含显式换行的文字。</param>
    /// <param name="maximumWidth">可用宽度。</param>
    /// <param name="measure">整串实际度量，不把字符宽度简单相加。</param>
    /// <returns>完整文本元素组成的行。</returns>
    public static IReadOnlyList<string> WrapLine(string text, double maximumWidth, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        return WrapLineRanges(text, maximumWidth, (start, length) => measure(text.Substring(start, length)))
            .Select(range => text[range]).ToArray();
    }

    /// <summary>按完整文本元素返回原文字范围，允许富文本按位置度量不同样式；不靠候选文字反查位置，以免同文不同样式错配。</summary>
    /// <param name="text">不含显式换行的一行文字。</param>
    /// <param name="maximumWidth">调用方单位中的可用宽度；非正值保持整行。</param>
    /// <param name="measure">按UTF-16起点和长度测量完整候选范围，单位与可用宽度一致。</param>
    /// <returns>有序、无遗漏且不拆Unicode文本元素的范围；超宽单元素整体保留供绘制端裁剪。</returns>
    public static IReadOnlyList<Range> WrapLineRanges(string text, double maximumWidth, Func<int, int, double> measure)
        => WrapLineRanges(text, maximumWidth, measure, false);

    /// <summary>旧宿主在字母数字串中间溢出时尽量把整词移到下一行，超长单词仍按文本元素拆开。</summary>
    /// <param name="text">不含换行符的原始段落。</param>
    /// <param name="maximumWidth">可用宽度，单位与测量结果相同。</param>
    /// <param name="measure">按 UTF-16 区间测量原文的回调。</param>
    /// <param name="keepWords">是否沿用旧宿主的分词、标点避头及段末空白规则。</param>
    /// <returns>覆盖整个段落、按原文顺序排列的视觉行范围。</returns>
    internal static IReadOnlyList<Range> WrapLineRanges(string text, double maximumWidth, Func<int, int, double> measure, bool keepWords)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        if (text.Length == 0 || maximumWidth <= 0 || measure(0, text.Length) <= maximumWidth) return [0..text.Length];
        List<Range> lines = [];
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int visibleEnd = keepWords ? text.AsSpan().TrimEnd().Length : text.Length;
        int lineStart = 0, lineEnd = 0;
        for (int index = 0; index < starts.Length; index++)
        {
            // 末尾空白仍属于本行原文。仅这些空白越界时不能增加空行并挤掉下一段的末行。
            if (lineEnd >= visibleEnd)
            {
                lineEnd = text.Length;
                break;
            }
            int end = index + 1 < starts.Length ? starts[index + 1] : text.Length;
            if (lineEnd > lineStart && measure(lineStart, end - lineStart) > maximumWidth)
            {
                if (keepWords)
                {
                    int word = index;
                    // 结尾标点不能单独起行。上一文字元素和标点确实可同处一行才退回，窄框仍保证向前推进。
                    if (word > 0 && starts[word - 1] > lineStart && IsClosingPunctuation(text[lineEnd])
                        && !char.IsWhiteSpace(text[starts[word - 1]])
                        && measure(starts[word - 1], end - starts[word - 1]) <= maximumWidth)
                        word--;
                    if (IsWordCharacter(text[starts[word]]))
                        while (word > 0 && starts[word] > lineStart && IsWordCharacter(text[starts[word - 1]])) word--;
                    if (starts[word] > lineStart && word < index)
                    {
                        // 退回词首后重新度量下一行，避免把一个比整行还宽的词塞进新行。
                        lineEnd = starts[word];
                        index = word;
                        end = starts[word + 1];
                    }
                }
                lines.Add(lineStart..lineEnd);
                lineStart = lineEnd;
            }
            lineEnd = end;
        }
        if (lineEnd > lineStart) lines.Add(lineStart..lineEnd);
        return lines;
    }

    /// <summary>判断自动折行时需与前一文字元素一起移动的句末标点及右括号。显式换行不改变。</summary>
    /// <param name="value">待换行的文字元素首字符。</param>
    /// <returns>是否应避免将此标点移到行首。</returns>
    private static bool IsClosingPunctuation(char value) => "、。，．：；？！）］｝」』】〕〉》”’…:;,.!?)]}".Contains(value);

    /// <summary>拉丁扩展、希腊、西里尔、希伯来和阿拉伯文字按词换行。中日韩文字保留逐字换行。</summary>
    /// <param name="value">文字元素的首字符。</param>
    /// <returns>当前字符能否与相邻字母或数字构成一个词。</returns>
    private static bool IsWordCharacter(char value) => char.IsLetterOrDigit(value)
        && (value <= '\u06ff' || value is >= '\u1e00' and <= '\u1fff');
}

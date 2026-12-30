using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>提供 HTML、RTF 与纯文本统一的安全纯文本提取能力。</summary>
public static partial class RichTextPlainTextConverter
{
    private static readonly HashSet<string> IgnoredDestinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "header", "footer",
        "fldinst", "xmlopen", "xmlclose", "datafield", "generator",
    };

    /// <summary>把布局富文本转换为不含活动标记和 RTF 控制字的可显示文本。</summary>
    /// <param name="content">布局阶段的富文本内容。</param>
    /// <returns>适用于设计预览、PDF、Office 和纯文本导出的安全文本。</returns>
    public static string ToPlainText(RichTextLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.MeasuredLines is { } lines) return string.Join("\n", lines.Select(line => string.Concat(line.Runs.Select(run => run.Text))));
        if (content.IsRtf) return FromRtf(content.Content, content.PicturesInParagraph);
        if (!content.IsHtml) return content.Content;
        string withLines = HtmlBlockEndRegex().Replace(content.Content, "\n");
        return WebUtility.HtmlDecode(HtmlTagRegex().Replace(withLines, string.Empty));
    }

    /// <summary>提取 RTF 正文，支持分组目标忽略、Unicode、十六进制字符和常用段落控制字。</summary>
    /// <param name="rtf">FastReport RichObject 中的原始 RTF。</param>
    /// <param name="includePicturesInParagraph">是否在图片目标出现处输出可见的位置标记。</param>
    /// <returns>解码后的正文；保留有效空白/空段，只省略最后par的段落终止符；非RTF原样返回。</returns>
    public static string FromRtf(string? rtf, bool includePicturesInParagraph = false)
        => string.Concat(ParseRtfRuns(rtf, includePicturesInParagraph).Select(run => run.Text));

    /// <summary>把 RTF 解析为连续字符样式片段，供 HTML、PDF 和 Office 输出共享。</summary>
    /// <param name="rtf">FastReport RichObject 中的原始 RTF。</param>
    /// <param name="includePicturesInParagraph">是否把段内图片转换为继承当前样式的位置标记。</param>
    /// <returns>按原文顺序排列且相邻同样式已合并的片段；空白样式段有布局意义，不裁剪正文。</returns>
    public static IReadOnlyList<RichTextLayoutRun> ParseRtfRuns(string? rtf, bool includePicturesInParagraph = false)
    {
        if (string.IsNullOrEmpty(rtf)) return [];
        if (!rtf.TrimStart().StartsWith(@"{\rtf", StringComparison.OrdinalIgnoreCase)) return [new RichTextLayoutRun { Text = rtf }];
        List<string?> colors = [];
        Dictionary<int, RtfFontDefinition> fonts = [];
        int defaultFontIndex = 0;
        List<RichTextLayoutRun> runs = [];
        Stack<RtfState> groups = new();
        RtfState state = CreateInitialRtfState(defaultFontIndex);
        int fallbackCharactersToSkip = 0;
        bool endsParagraph = false;
        List<byte> pendingBytes = [];
        Dictionary<int, System.Text.Encoding> encodings = [];
        void AppendText(string text, bool paragraph = false)
        {
            if (state.InFontTable)
            {
                if (CanReadFontName(state)) state.FontDefinition!.AppendText(text);
                return;
            }
            AppendRun(runs, text, state, colors, fonts); endsParagraph = paragraph;
        }
        void FlushBytes()
        {
            if (pendingBytes.Count == 0) return;
            if (CanReadFontName(state)) state.FontDefinition!.AppendBytes(pendingBytes);
            else
            {
                int codePage = fonts.TryGetValue(state.FontIndex, out var font) ? font.CodePage ?? state.CodePage : state.CodePage;
                AppendText(DecodeRtfBytes(pendingBytes, codePage, encodings));
            }
            pendingBytes.Clear();
        }
        for (int index = 0; index < rtf.Length; index++)
        {
            char current = rtf[index];
            if (current == '{') { FlushBytes(); fallbackCharactersToSkip = 0; EnterRtfGroup(ref state, groups); continue; }
            if (current == '}')
            {
                FlushBytes();
                ValidateUnicodeAlternative(state);
                if (state.ColorTable is { } table && (groups.Count == 0 || !ReferenceEquals(table, groups.Peek().ColorTable)))
                    table.ValidateComplete();
                fallbackCharactersToSkip = 0;
                if (groups.Count > 0) state = groups.Pop();
                if (groups.Count == 0) break;
                continue;
            }
            // 根组外的文件缩进不属于正文；组内空格是有意义的字符，不能事后Trim。
            if (groups.Count == 0) continue;
            if (current != '\\')
            {
                if (current is '\r' or '\n') continue;
                state.UnicodeHeaderAllowed = false;
                if (fallbackCharactersToSkip > 0) { fallbackCharactersToSkip--; continue; }
                if (current == ';' && CanReadRtfColor(state))
                { FlushBytes(); state.ColorTable!.FinishEntry(); continue; }
                if (!state.Suppressed && state.Alternative is null && state.InFontTable && !state.SkipFontName && current == ';')
                { FlushBytes(); if (state.FontDefinition is { } font) font.IsSealed = true; continue; }
                if (CanReadRtfText(state))
                {
                    // 连续十六进制/原始字节一起解码；不能在DBCS中间逐字节转换，也不能跨样式边界串接。
                    if (current <= byte.MaxValue) pendingBytes.Add((byte)current);
                    else { FlushBytes(); AppendText(current.ToString()); }
                }
                continue;
            }
            if (++index >= rtf.Length) break;
            char control = rtf[index];
            if (control is '\\' or '{' or '}' or ';')
            {
                state.UnicodeHeaderAllowed = false;
                if (fallbackCharactersToSkip > 0) fallbackCharactersToSkip--;
                else if (CanReadRtfText(state)) pendingBytes.Add((byte)control);
                continue;
            }
            if (control == '\'')
            {
                state.UnicodeHeaderAllowed = false;
                if (index + 2 < rtf.Length && byte.TryParse(rtf.AsSpan(index + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte value))
                {
                    if (fallbackCharactersToSkip > 0) fallbackCharactersToSkip--;
                    else if (CanReadRtfText(state)) pendingBytes.Add(value);
                    index += 2;
                }
                continue;
            }
            if (!char.IsLetter(control))
            {
                if (fallbackCharactersToSkip > 0) { fallbackCharactersToSkip--; continue; }
                FlushBytes();
                if (control != '*') state.UnicodeHeaderAllowed = false;
                if (control == '*')
                {
                    state.Ignorable = true;
                    if (state.InFontTable) state.SkipFontName = true;
                    if (state.ColorTable is not null) state.SkipColorTable = true;
                }
                else if (CanReadRtfText(state) && control == '~') AppendText("\u00A0");
                else if (CanReadRtfText(state) && control == '_') AppendText("\u2011");
                continue;
            }
            int wordStart = index;
            while (index + 1 < rtf.Length && char.IsLetter(rtf[index + 1])) index++;
            string word = rtf[wordStart..(index + 1)];
            int sign = 1;
            if (index + 1 < rtf.Length && rtf[index + 1] == '-') { sign = -1; index++; }
            int numberStart = index + 1;
            while (index + 1 < rtf.Length && char.IsDigit(rtf[index + 1])) index++;
            int? parameter = index >= numberStart && int.TryParse(rtf.AsSpan(numberStart, index - numberStart + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed * sign : null;
            if (index + 1 < rtf.Length && rtf[index + 1] == ' ') index++;
            if (fallbackCharactersToSkip > 0)
            {
                fallbackCharactersToSkip--;
                if (word.Equals("bin", StringComparison.OrdinalIgnoreCase) && parameter is > 0)
                    index = AdvanceFallbackBinary(index, parameter.Value, rtf.Length);
                continue;
            }
            FlushBytes();
            if (ReadUnicodeAlternative(word, ref state)) continue;
            // 二进制数据中的花括号不是语法边界，嵌入字体/图片不能提前关闭字体表或根组。
            if (word.Equals("bin", StringComparison.OrdinalIgnoreCase) && parameter is > 0)
            { index = AdvanceFallbackBinary(index, parameter.Value, rtf.Length); continue; }
            if (state.Suppressed) continue;
            ReadColorControl(word, parameter, ref state, colors);
            ReadFontControl(word, parameter, ref state, fonts);
            if (word.Equals("pict", StringComparison.OrdinalIgnoreCase) && includePicturesInParagraph && !state.Ignorable)
            {
                AppendText("[图片]");
            }
            if (IgnoredDestinations.Contains(word)) state.Ignorable = true;
            if (word.Equals("uc", StringComparison.OrdinalIgnoreCase) && parameter.HasValue) state.UnicodeSkipCount = Math.Max(0, parameter.Value);
            if (state.Ignorable && !CanReadFontName(state)) continue;
            switch (word.ToLowerInvariant())
            {
                case "deff" when parameter is >= 0: defaultFontIndex = parameter.Value; state.FontIndex = defaultFontIndex; break;
                case "ansi": state.CodePage = 1252; break;
                case "mac": state.CodePage = 10000; break;
                case "pc": state.CodePage = 437; break;
                case "pca": state.CodePage = 850; break;
                case "ansicpg":
                    state.CodePage = parameter ?? 0;
                    break;
                case "u" when parameter.HasValue:
                    AppendText(((char)(ushort)parameter.Value).ToString());
                    fallbackCharactersToSkip = state.UnicodeSkipCount;
                    break;
                case "par": AppendText("\n", paragraph: true); break;
                case "pard": case "ql": state.ParagraphAlignment = TextHorizontalAlignment.Left; break;
                case "qc": state.ParagraphAlignment = TextHorizontalAlignment.Center; break;
                case "qr": state.ParagraphAlignment = TextHorizontalAlignment.Right; break;
                case "qj": state.ParagraphAlignment = TextHorizontalAlignment.Justify; break;
                case "line": AppendText("\n"); break;
                case "tab": AppendText("\t"); break;
                case "emdash": AppendText("\u2014"); break;
                case "endash": AppendText("\u2013"); break;
                case "bullet": AppendText("\u2022"); break;
                case "lquote": AppendText("\u2018"); break;
                case "rquote": AppendText("\u2019"); break;
                case "ldblquote": AppendText("\u201C"); break;
                case "rdblquote": AppendText("\u201D"); break;
                case "b": state.Bold = parameter is not 0; break;
                case "i": state.Italic = parameter is not 0; break;
                case "ul": state.Underline = parameter is not 0; break;
                case "ulnone": state.Underline = false; break;
                case "fs" when parameter is > 0: state.FontSize = parameter.Value / 2d; break;
                case "cf" when parameter is >= 0: state.ColorIndex = parameter.Value; break;
                case "cb" when parameter is >= 0: case "highlight" when parameter is >= 0:
                    state.BackgroundColorIndex = parameter.Value; break;
                case "f" when parameter is >= 0: state.FontIndex = parameter.Value; break;
                case "plain": state.Bold = state.Italic = state.Underline = false; state.FontSize = null; state.ColorIndex = 0;
                    state.BackgroundColorIndex = null; state.FontIndex = defaultFontIndex; break;
            }
        }
        FlushBytes();
        ValidateUnicodeAlternative(state);
        state.ColorTable?.ValidateComplete();
        foreach (var pendingGroup in groups)
        { ValidateUnicodeAlternative(pendingGroup); pendingGroup.ColorTable?.ValidateComplete(); }
        // 最后par关闭已有段落，不额外生成未声明的段落；只去掉这一个终止符。
        // 空Run保留该段字体，确保最后一个显式空段仍按自身字号测量。
        if (endsParagraph && runs.Count > 0) runs[^1].Text = runs[^1].Text[..^1];
        return runs;
    }

    /// <summary>追加文字并把相邻同样式字符合并，控制长 RTF 的布局对象数量。</summary>
    private static void AppendRun(List<RichTextLayoutRun> runs, string text, RtfState state, IReadOnlyList<string?> colors, IReadOnlyDictionary<int, RtfFontDefinition> fonts)
    {
        string? color = state.ColorIndex >= 0 && state.ColorIndex < colors.Count ? colors[state.ColorIndex] : null;
        string? background = state.BackgroundColorIndex is int backgroundIndex && backgroundIndex >= 0 && backgroundIndex < colors.Count ? colors[backgroundIndex] : null;
        string? fontFamily = fonts.TryGetValue(state.FontIndex, out var font) ? font.GetFamily() : null;
        RichTextLayoutRun? last = runs.LastOrDefault();
        if (last is not null && last.Bold == state.Bold && last.Italic == state.Italic && last.Underline == state.Underline
            && last.ParagraphAlignment == state.ParagraphAlignment && last.FontSize == state.FontSize
            && string.Equals(last.FontFamily, fontFamily, StringComparison.OrdinalIgnoreCase)
            && string.Equals(last.Foreground, color, StringComparison.OrdinalIgnoreCase)
            && string.Equals(last.Background, background, StringComparison.OrdinalIgnoreCase))
        {
            last.Text += text;
            return;
        }
        runs.Add(new RichTextLayoutRun { Text = text, Bold = state.Bold, Italic = state.Italic, Underline = state.Underline,
            FontSize = state.FontSize, FontFamily = fontFamily, Foreground = color, Background = background, ParagraphAlignment = state.ParagraphAlignment });
    }

    [GeneratedRegex(@"<(br|/p|/div|/li|/h[1-6])\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlBlockEndRegex();
    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    /// <summary>RTF缺省uc为1；纯文本和样式入口共享初始规则，分组内的显式uc0仍可覆盖。</summary>
    private static RtfState CreateInitialRtfState(int fontIndex = 0) => new() { FontIndex = fontIndex, UnicodeSkipCount = 1, CodePage = 1252 };

    /// <summary>bin及其数据在Unicode后备区只算一个字符；用长整型限制边界，损坏长度不应溢出或越过原文。</summary>
    private static int AdvanceFallbackBinary(int index, int length, int sourceLength) => (int)Math.Min(sourceLength - 1, (long)index + length);

    /// <summary>保存进入当前 RTF 分组时可继承并在分组结束后恢复的解析状态。</summary>
    private struct RtfState
    {
        public bool Ignorable;
        public int UnicodeSkipCount;
        public bool Bold;
        public bool Italic;
        public bool Underline;
        public TextHorizontalAlignment? ParagraphAlignment;
        public double? FontSize;
        public int FontIndex;
        public int ColorIndex;
        public int? BackgroundColorIndex;
        public int CodePage;
        public bool InFontTable;
        public bool SkipFontName;
        public RtfFontDefinition? FontDefinition;
        // 当前颜色表的条目累积器跨正常子组共享；忽略状态按组复制，避免元数据目标修改表。
        public RtfColorTable? ColorTable;
        public bool SkipColorTable;
        // ANSI后备分支使用独立抑制标记，不能被其中的已知目标或字体元数据重新开启。
        public bool Suppressed;
        // 仅upr拥有者持有；进入子组后清空，保证嵌套分组不计为并列分支。
        public RtfUnicodeAlternative? Alternative;
        // 组头ud可恢复进入前的目标状态；读到其他控制字/字符后资格立即失效。
        public bool UnicodeHeaderAllowed;
        public bool UnicodeHeaderIgnorable;
        public bool UnicodeHeaderSkipFontName;
        public bool UnicodeHeaderSkipColorTable;
        public bool UnicodeHeaderSuppressed;
        public RtfUnicodeAlternative? UnicodeBranchOwner;
    }
}

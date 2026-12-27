using System.Text;

namespace ArtsReport.Layout;

/// <summary>提供与平台字体 API 无关的文本换行结果，供自动高度和跨页拆分共用同一套边界。</summary>
internal static class TextLayoutLineBreaker
{
    /// <summary>按与换行器相同的字符宽度规则计算最长显式文本行的毫米宽度。</summary>
    public static double MeasureLongestLine(string text, double fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        double emWidth = Math.Max(1, fontSize) * 0.3527777778;
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
            .Max(line => line.EnumerateRunes().Sum(rune => GetRuneWidthFactor(rune) * emWidth));
    }

    /// <summary>按显式换行、组件宽度、字号和 WordWrap 设置生成稳定的视觉文本行。</summary>
    public static IReadOnlyList<string> BreakLines(string text, double width, double fontSize, bool wordWrap)
    {
        if (string.IsNullOrEmpty(text)) return [];
        string[] paragraphs = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (!wordWrap || width <= 0) return paragraphs;

        List<string> lines = [];
        double emWidth = Math.Max(1, fontSize) * 0.3527777778;
        foreach (string paragraph in paragraphs)
        {
            if (paragraph.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            StringBuilder line = new();
            double usedWidth = 0;
            foreach (Rune rune in paragraph.EnumerateRunes())
            {
                double runeWidth = GetRuneWidthFactor(rune) * emWidth;
                if (line.Length > 0 && usedWidth + runeWidth > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                    usedWidth = 0;
                }
                line.Append(rune.ToString());
                usedWidth += runeWidth;
            }
            lines.Add(line.ToString());
        }
        return lines;
    }

    /// <summary>返回字符相对字号的保守宽度；东亚宽字符和 emoji 按一个全角字处理。</summary>
    private static double GetRuneWidthFactor(Rune rune)
    {
        int value = rune.Value;
        if (Rune.IsWhiteSpace(rune)) return .35;
        if (value is >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF or >= 0x1F000) return 1;
        if (value <= 0x7F)
        {
            char character = (char)value;
            if ("ilI.,'`!|:;".Contains(character)) return .3;
            if ("MW@#%&".Contains(character)) return .9;
            return .55;
        }
        return .62;
    }
}

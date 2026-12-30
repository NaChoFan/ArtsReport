using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>设计画布与预览共用的分格文字几何。尺寸和格距均为毫米，末尾余量不分摊到各格。</summary>
internal readonly record struct CellularTextGrid
{
    /// <summary>获取实际列数。</summary>
    public int Columns { get; }
    /// <summary>获取实际行数。</summary>
    public int Rows { get; }
    /// <summary>获取字格宽度。</summary>
    public double Width { get; }
    /// <summary>获取字格高度。</summary>
    public double Height { get; }
    /// <summary>获取水平格距。</summary>
    public double GapX { get; }
    /// <summary>获取垂直格距。</summary>
    public double GapY { get; }

    /// <summary>自动格以字号的一倍半估算正方形，向上取整到半毫米。显式宽高可以分别覆盖自动值。</summary>
    /// <param name="source">源组件。</param>
    /// <param name="width">最终可用宽度。</param>
    /// <param name="height">最终可用高度。</param>
    /// <param name="fontSize">最终字号，单位磅。</param>
    public CellularTextGrid(CellularTextObject source, double width, double height, double fontSize)
    {
        double size = Math.Ceiling(Math.Max(1, fontSize) * 25.4 / 72 * 1.5 * 2) / 2;
        Width = source.CellWidth > 0 ? source.CellWidth : size;
        Height = source.CellHeight > 0 ? source.CellHeight : size;
        GapX = Math.Max(0, source.HorizontalSpacing);
        GapY = Math.Max(0, source.VerticalSpacing);
        Columns = Count(width, Width, GapX);
        Rows = Count(height, Height, GapY);
        if ((long)Columns * Rows > 100_000) throw new ReportLayoutException("分格文本的字格过多，请增大字格或减小组件尺寸。");

        // 换算自 FRX 的浮点数在完整容纳最后一格时可能落在整数下方。
        static int Count(double available, double cell, double gap) =>
            (int)Math.Clamp(Math.Floor((available + gap) / (cell + gap) + 1e-8), 1, 100_001);
    }

    /// <summary>为每行独立应用对齐和自动折行；不开启按词折行时，连续字符仍然流入下一排字格。</summary>
    /// <param name="text">计算后的正文。</param>
    /// <param name="wrapWords">是否优先在单词间的空白处断行。</param>
    /// <param name="alignment">每排字格的水平对齐。</param>
    /// <returns>行优先顺序的全部字格，包括未用到的空格。</returns>
    public string[] Arrange(string text, bool wrapWords, TextHorizontalAlignment alignment)
    {
        string[] cells = new string[Rows * Columns];
        Array.Fill(cells, string.Empty);
        int row = 0;
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            int[] offsets = StringInfo.ParseCombiningCharacters(line);
            int start = 0;
            do
            {
                if (row >= Rows) return cells;
                int end = Math.Min(start + Columns, offsets.Length);
                int next = end;
                if (wrapWords && end < offsets.Length)
                {
                    int split = end;
                    while (split > start && !char.IsWhiteSpace(line, offsets[split])) split--;
                    if (split > start)
                    {
                        next = split;
                        while (next < offsets.Length && char.IsWhiteSpace(line, offsets[next])) next++;
                        end = split;
                        while (end > start && char.IsWhiteSpace(line, offsets[end - 1])) end--;
                    }
                }
                int free = Columns - (end - start);
                int column = alignment switch
                {
                    TextHorizontalAlignment.Center => free / 2,
                    TextHorizontalAlignment.Right => free,
                    _ => 0,
                };
                for (int i = start; i < end; i++)
                {
                    int after = i + 1 < offsets.Length ? offsets[i + 1] : line.Length;
                    cells[row * Columns + column++] = line[offsets[i]..after];
                }
                start = next;
                row++;
            } while (start < offsets.Length);
        }
        return cells;
    }
}

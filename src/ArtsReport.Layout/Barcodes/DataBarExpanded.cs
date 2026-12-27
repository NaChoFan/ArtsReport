namespace ArtsReport.Layout.Barcodes;

/// <summary>从 12 位数据字符生成 DataBar Expanded 的字符对、模 211 校验字符和定位图案。</summary>
internal static class DataBarExpanded
{
    private static readonly (int Start, int EvenCount, int MaxOdd)[] Groups =
        [(0, 4, 7), (348, 20, 5), (1388, 52, 4), (2948, 104, 3), (3988, 204, 1)];
    private static readonly string[] Finders = ["18411", "36411", "34611", "32811", "26511", "22911"];
    private static readonly string[] Sequences =
        ["AA", "ABB", "ACBD", "AEBDC", "AEBDDF", "AEBDEFF", "AABBCCDD", "AABBCCDEE", "AABBCCDEFF", "AABBCDDEEFF"];

    /// <summary>先按最终长度选择定位序列，再把各个符号字符放在定位图案左右两侧。</summary>
    /// <param name="value">原始括号式 GS1 字段串。</param>
    /// <param name="stacked">是否启用多行排版。</param>
    /// <param name="columns">多行符号的模块宽度，单行或失败为零。</param>
    /// <param name="diagnostic">数据不合法或容量不足的原因。</param>
    /// <returns>线性模块或已按行展开的矩阵模块。</returns>
    internal static List<bool> Encode(string value, bool stacked, out int columns, out string? diagnostic)
    {
        columns = 0;
        int[]? words = DataBarExpandedData.Create(value, stacked, out diagnostic);
        if (words is null) return [];
        string sequence = Sequences[words.Length / 2 - 1];
        int[][] symbols = new int[words.Length + 1][];
        int checksum = 0;
        for (int i = 1; i < symbols.Length; i++)
        {
            symbols[i] = Character(words[i - 1]);
            // 校验权重从 A1 右侧的首段开始。定位种类、朝向、左右位置依次选中八段的起始指数。
            int offset = (sequence[i / 2] - 'A') * 4 + i % 4 - 1;
            int weight = 1;
            for (int k = 0; k < 8 * offset; k++) weight = weight * 3 % 211;
            foreach (int width in symbols[i])
            {
                checksum = (checksum + width * weight) % 211;
                weight = weight * 3 % 211;
            }
        }
        symbols[0] = Character((symbols.Length - 4) * 211 + checksum);

        List<int[]> pairs = new(sequence.Length);
        for (int i = 0; i < sequence.Length; i++)
        {
            IEnumerable<int> finder = Finders[sequence[i] - 'A'].Select(ch => ch - '0');
            if (i % 2 == 1) finder = finder.Reverse();
            IEnumerable<int> right = 2 * i + 1 < symbols.Length ? Enumerable.Reverse(symbols[2 * i + 1]) : [];
            pairs.Add([.. symbols[2 * i], .. finder, .. right]);
        }
        if (stacked) return DataBarRows.Expanded(pairs, out columns);
        return DataBarEncoder.Expand([1, 1, .. pairs.SelectMany(pair => pair), 1, 1]);
    }

    /// <summary>按 17 模块、四条四空的分组约束将整数拆成奇偶段宽。</summary>
    /// <param name="value">数据字符或模 211 校验字符。</param>
    /// <returns>八个按编码顺序交错排列的段宽。</returns>
    private static int[] Character(int value)
    {
        int group = Array.FindLastIndex(Groups, g => g.Start <= value);
        var (start, count, max) = Groups[group];
        int odd = 12 - 2 * group;
        int[] a = DataBarEncoder.Widths((value - start) / count, odd, max, true);
        int[] b = DataBarEncoder.Widths((value - start) % count, 17 - odd, 9 - max, false);
        return [a[0], b[0], a[1], b[1], a[2], b[2], a[3], b[3]];
    }
}

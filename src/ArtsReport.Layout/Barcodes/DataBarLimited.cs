namespace ArtsReport.Layout.Barcodes;

/// <summary>按 ISO/IEC 24724 第 6 节生成独立的 DataBar Limited，不设置复合码链接位。</summary>
internal static class DataBarLimited
{
    private static readonly (int Start, int OddSum, int MaxOdd, int EvenCount)[] Groups =
    [
        (0, 17, 6, 28), (183064, 13, 5, 728), (820064, 9, 3, 6454), (1000776, 15, 5, 203),
        (1491021, 11, 4, 2408), (1979845, 19, 8, 1), (1996939, 7, 1, 16632)
    ];

    // 表 7 的定位图案由两组总宽为 9、最后一段恒为 1 的七元组构成。记录各奇数组合允许的偶数组合序号。
    private static readonly (int Odd, int[] Even)[] FinderRanks =
    [
        (0, [.. Enumerable.Range(0, 21)]), (1, [.. Enumerable.Range(0, 21)]),
        (2, [0, 1, 3, 10, 15]), (3, [0, 1, 2, 3, 10, 11, 12, 13, 14, 15, 16, 19]),
        (6, [0, 1, 2, 3, 4, 6, 15, 16, 17, 18, 19, 20]), (10, [0, 1, 2, 3, 4, 5, 6, 7, 10]),
        (15, [1, 2, 3, 4, 5, 7, 8, 11]), (16, [1])
    ];

    /// <summary>按 2013571 进制拆分两侧数据字符，通过模 89 加权余数选择中间定位图案。</summary>
    /// <param name="number">首位已限制为 0 或 1 的 GTIN-14 正文，不包含末位。</param>
    /// <returns>包含末尾五个空白保护模块的 79 模块符号。</returns>
    internal static List<bool> Encode(long number)
    {
        int[] left = Character((int)(number / 2013571)), right = Character((int)(number % 2013571));
        int check = 0, weight = 1;
        foreach (int width in left.Concat(right))
        {
            check = (check + width * weight) % 89;
            weight = weight * 3 % 89;
        }

        foreach (var (odd, even) in FinderRanks)
        {
            if (check < even.Length)
            {
                int[] finder = Interleave(DataBarEncoder.Widths(odd, 8, 3, false, 6), DataBarEncoder.Widths(even[check], 8, 3, false, 6));
                return DataBarEncoder.Expand([1, 1, .. left, .. finder, 1, 1, .. right, 1, 1, 5]);
            }
            check -= even.Length;
        }
        throw new InvalidOperationException("GS1 DataBar Limited 校验图案缺失。");
    }

    /// <summary>按组表拆分奇偶宽度，偶数组合必须有一个单模块段。</summary>
    /// <param name="value">单个数据字符的编号。</param>
    /// <returns>总计 26 个模块的十四段宽度。</returns>
    private static int[] Character(int value)
    {
        var (start, odd, max, count) = Groups.Last(g => g.Start <= value);
        return Interleave(DataBarEncoder.Widths((value - start) / count, odd, max, false, 7),
            DataBarEncoder.Widths((value - start) % count, 26 - odd, 9 - max, true, 7));
    }

    /// <summary>按奇、偶下标交错合并两组等长段宽，供定位图案及正文使用。</summary>
    /// <param name="odd">奇数位置的宽度。</param>
    /// <param name="even">偶数位置的宽度。</param>
    /// <returns>按模块读取顺序排列的宽度。</returns>
    private static int[] Interleave(int[] odd, int[] even)
    {
        int[] result = new int[odd.Length * 2];
        for (int i = 0; i < odd.Length; i++)
        {
            result[2 * i] = odd[i];
            result[2 * i + 1] = even[i];
        }
        return result;
    }
}

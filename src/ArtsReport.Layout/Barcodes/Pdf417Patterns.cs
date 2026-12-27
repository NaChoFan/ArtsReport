namespace ArtsReport.Layout.Barcodes;

/// <summary>按 17 模块、四条四空的约束生成三个簇。保留位图只区分候选是否为标准码字。</summary>
internal static class Pdf417Patterns
{
    // 仅以下候选标志由 ZXing.Net 0.16.10 的 PDF417Common.SYMBOL_TABLE 核对得出。
    // Copyright ZXing authors and ZXing.Net contributors. Apache-2.0，见本目录 Notices。
    // 每组 4 位按低位优先标出下述候选枚举的取舍，不包含任何第三方实现代码。
    private static readonly string[] Selected =
    [
        "FF2BCFB0CF3C3AFFEBEFF8F3FEFFAEFBEBEFFBFFAEFFA2AA28FFB0FFACFABFFF3F55D5B40F5BE40F63FFFFEDA975BC" +
        "75F4FEEFFF7DABDCBDBEFFFAEDA415594100C7F5DF7D7FFF77B6E631F9DBCBDFF7F9BE65F572BC331FEC6D7FFF3B7F" +
        "FA96B5DBD5FF7BF776F5555A2920008CEFEFFFFEBFC57BA7BBFFFB5DBF6E4BDAEDEEFFDDFB3BFFEC9B3FFF7FF6F777" +
        "FAAAAAA002BAAE3FFA55F7F7D57FDEADDFD5F77F7777FDFFF7000000000000000000000000000000000000000",
        "FFFFFFFFFFFFFBF7FFFFFFFFFFFF7FFFFFFFFFFFFFFFFFFFFFF7F3FFFFFFFFFFF7FFFFBF9DBF75FEF5DBF75F6FEFFF" +
        "BDFBDFBDFBDFFF7FFE7FFEFFFFFFFCFFFFFFFFFFFFF6FF6FF6FF6FFFFFDFF5FFDEFDEFDEFFFFFFFFFFFFFFFFFFFFFF" +
        "FDFDFDFDFFFFFFFFFFFFFFFFFFF7FFFFFFFFFFFFFFFFFFFCFCFFFFFFFFEFF00",
        "FF7EFFEFFFFF7FF7FFFFFFFFFFFFFFF7FFFFBFFFFFFFFFFF5DBFFDFFFFFFFFBDFFFFFFFEFFFFFFFFFFFFFFF6FFFFFF" +
        "FFFAEDFDEFFFFF6FFFFF7FFFFFFFBFFFFBFFFFFEEFFFFFF5DBFBDFFFFFBDFFFFFDFFFFFCFFFFFFBFFFFFDEFFFFF5DB" +
        "FBDFFFF6FFFFBFF7CFFFFFFFEFFFDBFFFFEF6FFFFFFFFFFFF7FFFFFFFFFF000",
    ];

    private static readonly int[,] Patterns = Build();

    /// <summary>取得指定行的 17 位符号，左侧为高位。</summary>
    /// <param name="cluster">从零开始的行号模三。</param>
    /// <param name="value">0 到 928 的码字编号。</param>
    /// <returns>不含相邻保护条的二进制模块。</returns>
    internal static int Get(int cluster, int value) => Patterns[cluster, value];

    /// <summary>按相邻段的五个边距排序，同一组边距内再按前两段宽排序，每簇保留 929 个符号。</summary>
    /// <returns>行簇、码字到图案的只读查询表。</returns>
    /// <exception cref="InvalidOperationException">标准候选标志与图案数量不一致。</exception>
    private static int[,] Build()
    {
        SortedDictionary<int, int>[] candidates = [new(), new(), new()];
        Enumerate(candidates, stackalloc int[8], 0, 17);
        int[,] output = new int[3, 929];
        for (int cluster = 0; cluster < 3; cluster++)
        {
            int index = 0, word = 0;
            foreach (int pattern in candidates[cluster].Values)
            {
                int flags = "0123456789ABCDEF".IndexOf(Selected[cluster][index / 4]);
                if ((flags & (1 << (index % 4))) != 0) output[cluster, word++] = pattern;
                index++;
            }
            if (word != 929) throw new InvalidOperationException("PDF417 标准图案簇容量不正确。");
        }
        return output;
    }

    /// <summary>每段宽 1 至 6 个模块，枚举各宽度合法且条宽差值属于三个行簇的候选图案。</summary>
    /// <param name="candidates">按簇收集排序键和图案。</param>
    /// <param name="widths">当前递归共用的八段宽度。</param>
    /// <param name="index">正在选择的段。</param>
    /// <param name="remaining">未分配的模块数。</param>
    private static void Enumerate(SortedDictionary<int, int>[] candidates, Span<int> widths, int index, int remaining)
    {
        if (index < 8)
        {
            int rest = 7 - index;
            for (int width = Math.Max(1, remaining - rest * 6); width <= Math.Min(6, remaining - rest); width++)
            {
                widths[index] = width;
                Enumerate(candidates, widths, index + 1, remaining - width);
            }
            return;
        }

        int cluster = (18 + widths[0] - widths[2] + widths[4] - widths[6]) % 9;
        if (cluster % 3 != 0) return;
        int key = 0, bits = 0;
        for (int i = 1; i <= 5; i++) key = key * 16 + widths[i] + widths[i + 1];
        key = key * 256 + widths[0] * 16 + widths[1];
        for (int i = 0; i < 8; i++)
        {
            bits <<= widths[i];
            if (i % 2 == 0) bits |= (1 << widths[i]) - 1;
        }
        candidates[cluster / 3].Add(key, bits);
    }
}

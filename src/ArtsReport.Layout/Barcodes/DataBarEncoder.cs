using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout.Barcodes;

/// <summary>生成不带复合码链接标记的 GS1 DataBar 商品码，提供各变体共用的宽度组合和条空展开。</summary>
internal static class DataBarEncoder
{
    private static readonly string[] Finders = ["38211", "35511", "33711", "31911", "27411", "25611", "23811", "15711", "13911"];
    private static readonly (int Start, int Subset, int MaxOdd)[] Outside =
        [(0, 1, 8), (161, 10, 6), (961, 34, 4), (2015, 70, 3), (2715, 126, 1)];
    private static readonly (int Start, int Subset, int MaxOdd)[] Inside =
        [(0, 4, 2), (336, 20, 4), (1036, 48, 6), (1516, 81, 8)];

    private static readonly int[,,] Counts = BuildCounts();

    /// <summary>校验商品主数据，按所选变体生成单行或两行符号。</summary>
    /// <param name="kind">仅接收基本商品码、截短型、两种堆叠商品码及 Limited。</param>
    /// <param name="value">十三位正文、完整 GTIN-14 或带 (01) 前缀的完整 GTIN-14。</param>
    /// <param name="columns">堆叠变体成功时为 50，截短型为 96，普通一维码和失败时为零。</param>
    /// <param name="diagnosticMessage">校验位或格式错误的说明，成功为空。</param>
    /// <returns>逐模块的深浅图案，首元素为空条，失败返回空表。</returns>
    internal static List<bool> Encode(BarcodeKind kind, string value, out int columns, out string? diagnosticMessage)
    {
        columns = 0;
        if (value.StartsWith("(01)", StringComparison.Ordinal))
        {
            if (value.Length != 18)
            {
                diagnosticMessage = "GS1 DataBar 的 (01) 后必须是完整的 14 位 GTIN。";
                return [];
            }
            value = value[4..];
        }
        string? gtin = RetailBarcodeEncoder.CompleteGtin(value, 14, "GS1 DataBar", out diagnosticMessage);
        if (gtin is null) return [];
        long number = long.Parse(gtin.AsSpan(0, 13), CultureInfo.InvariantCulture);
        if (kind == BarcodeKind.Gs1DataBarLimited)
        {
            if (gtin[0] is '0' or '1') return DataBarLimited.Encode(number);
            diagnosticMessage = "GS1 DataBar Limited 的 GTIN-14 首位必须为 0 或 1。";
            return [];
        }
        int left = (int)(number / 4537077), right = (int)(number % 4537077);
        int[][] widths =
        [
            Character(left / 1597, true), Character(left % 1597, false),
            Character(right / 1597, true), Character(right % 1597, false)
        ];

        // 模 79 加权，定位组合 8 和 72 保留，不参与普通商品码的选择。
        int check = 0, weight = 1;
        foreach (int[] character in widths)
        {
            foreach (int width in character)
            {
                check = (check + width * weight) % 79;
                weight = weight * 3 % 79;
            }
        }
        if (check >= 8) check++;
        if (check >= 72) check++;
        int[] runs = [1, 1, .. widths[0], .. Finders[check / 9].Select(c => c - '0'), .. Enumerable.Reverse(widths[1]),
            .. widths[3], .. Finders[check % 9].Reverse().Select(c => c - '0'), .. Enumerable.Reverse(widths[2]), 1, 1];
        List<bool> result = Expand(runs);
        if (kind == BarcodeKind.Gs1DataBar) return result;
        if (kind == BarcodeKind.Gs1DataBarTruncated)
        {
            // ISO/IEC 24724 第 5.3.1 节。截短型的条空序列与全向码相同，固定 13X 高度避免画布任意拉伸。
            columns = result.Count;
            List<bool> truncated = new(columns * 13);
            for (int row = 0; row < 13; row++) truncated.AddRange(result);
            return truncated;
        }
        columns = 50;
        return DataBarRows.Stack(result, kind == BarcodeKind.Gs1DataBarStackedOmnidirectional, check % 9 == 3);
    }

    /// <summary>按内外字符的组表拆分奇偶序号，分别选择宽度组合，再交错成八段。</summary>
    /// <param name="value">已拆成单个字符的整数编号。</param>
    /// <param name="outside">外侧字符有 16 个模块，内侧字符有 15 个模块。</param>
    /// <returns>未按左右方向翻转的段宽，亦用于校验。</returns>
    private static int[] Character(int value, bool outside)
    {
        var groups = outside ? Outside : Inside;
        int i = Array.FindLastIndex(groups, g => g.Start <= value);
        var (start, subset, widest) = groups[i];
        int quotient = (value - start) / subset, remainder = (value - start) % subset;
        int odd = outside ? 12 - 2 * i : 5 + 2 * i;
        int[] a = Widths(outside ? quotient : remainder, odd, widest, !outside);
        int[] b = Widths(outside ? remainder : quotient, (outside ? 16 : 15) - odd, 9 - widest, outside);
        return [a[0], b[0], a[1], b[1], a[2], b[2], a[3], b[3]];
    }

    /// <summary>从空条开始把交替的段宽展开成逐模块图案。各个成员共享相同的左侧保护条。</summary>
    /// <param name="runs">从左至右交替排列的空、条宽度。</param>
    /// <returns>逐模块的深浅位序，尚未进行偶数行反转。</returns>
    internal static List<bool> Expand(IReadOnlyList<int> runs)
    {
        List<bool> result = new(runs.Sum());
        for (int i = 0; i < runs.Count; i++)
            for (int j = 0; j < runs[i]; j++) result.Add(i % 2 != 0);
        return result;
    }

    /// <summary>预先计数各宽度限制下的有序组合，避免 Limited 的七段宽度逐一枚举。</summary>
    /// <returns>由最大宽度、剩余段数、剩余模块数索引的组合数。零段恰好有一种空组合。</returns>
    private static int[,,] BuildCounts()
    {
        int[,,] counts = new int[9, 8, 20];
        for (int max = 0; max <= 8; max++)
        {
            counts[max, 0, 0] = 1;
            for (int length = 1; length <= 7; length++)
            for (int sum = 1; sum <= 19; sum++)
            for (int width = 1; width <= Math.Min(max, sum); width++)
                counts[max, length, sum] += counts[max, length - 1, sum - width];
        }
        return counts;
    }

    /// <summary>按字典序选取有序宽度组合。要求窄段时排除所有段至少为二的组合。</summary>
    /// <param name="rank">所属分组内的零基序号。</param>
    /// <param name="sum">所有段宽度之和。</param>
    /// <param name="maximum">单段最大宽度。</param>
    /// <param name="narrow">为真时要求至少一段为单模块。</param>
    /// <param name="length">普通或扩展型为四段，受限型为七段。</param>
    /// <returns>按编码顺序读取的宽度。</returns>
    /// <exception cref="InvalidOperationException">内部组表与可表示范围不一致。</exception>
    internal static int[] Widths(int rank, int sum, int maximum, bool narrow, int length = 4)
    {
        int[] result = new int[length];
        for (int i = 0; i < length; i++)
        {
            int remaining = length - i - 1;
            for (int width = 1; width <= Math.Min(maximum, sum); width++)
            {
                int rest = sum - width;
                int choices = Counts[maximum, remaining, rest];
                // 所有剩余段均不为 1 时，可将每段减一，再按更小的上限查询组合数。
                if (narrow && width != 1 && rest >= remaining)
                    choices -= Counts[maximum - 1, remaining, rest - remaining];
                if (rank < choices)
                {
                    result[i] = width;
                    sum = rest;
                    narrow &= width != 1;
                    break;
                }
                rank -= choices;
            }
            if (result[i] == 0) throw new InvalidOperationException("GS1 DataBar 字符序号超出可用宽度组合。");
        }
        return result;
    }
}

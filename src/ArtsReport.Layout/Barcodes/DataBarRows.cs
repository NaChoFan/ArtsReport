namespace ArtsReport.Layout.Barcodes;

/// <summary>生成 DataBar 的堆叠行和分隔图案。模块按实际长宽比逐行展开，供各输出端共用。</summary>
internal static class DataBarRows
{
    /// <summary>在 96 模块全向码的正中间断开，补齐保护条和一层或三层分隔符。</summary>
    /// <param name="linear">带两端保护条的完整全向码。</param>
    /// <param name="omni">为真时采用上下各 33 模块的全向堆叠形式。</param>
    /// <param name="shift">右侧定位编号为 3 时须将唯一黑色分隔模块右移一格。</param>
    /// <returns>50 列、13 或 69 行的图案。</returns>
    internal static List<bool> Stack(List<bool> linear, bool omni, bool shift)
    {
        bool[] upper = [.. linear.Take(48), true, false];
        bool[] lower = [true, false, .. linear.Skip(48)];
        List<bool> result = new(50 * (omni ? 69 : 13));
        Repeat(result, upper, omni ? 33 : 5);
        if (omni)
        {
            result.AddRange(Separator(upper, [18]));
            result.AddRange(Middle(50));
            bool[] bottom = Separator(lower, [19]);
            if (shift) (bottom[28], bottom[29]) = (false, true);
            result.AddRange(bottom);
        }
        else
        {
            // 上下同色时取反色，异色时与左邻交替。保留两端各四个空白模块。
            bool[] row = new bool[50];
            for (int i = 1; i < 46; i++) row[i] = !(upper[i] == lower[i] ? upper[i] : row[i - 1]);
            Array.Clear(row, 0, 4);
            result.AddRange(row);
        }
        Repeat(result, lower, omni ? 33 : 7);
        return result;
    }

    /// <summary>每行布置两个字符对，只有两对的最短符号改为每行一对。偶数行按定位顺序镜像。</summary>
    /// <param name="pairs">含定位图案的段宽集合，最后一对允许缺少右侧数据字符。</param>
    /// <param name="columns">完整一行的宽度，53 或 102 个模块。</param>
    /// <returns>每个数据行高 34 个模块、行间三层分隔的图案。</returns>
    internal static List<bool> Expanded(List<int[]> pairs, out int columns)
    {
        int perRow = pairs.Count == 2 ? 1 : 2;
        columns = perRow * 49 + 4;
        List<bool> result = [];
        for (int start = 0; start < pairs.Count; start += perRow)
        {
            bool second = start / perRow % 2 == 1;
            int count = Math.Min(perRow, pairs.Count - start);
            List<bool> row = DataBarEncoder.Expand([1, 1, .. pairs.Skip(start).Take(count).SelectMany(pair => pair), 1, 1]);
            if (start % 2 == 1)
                for (int i = 0; i < row.Count; i++) row[i] = !row[i];
            bool[] separator = Separator(row, count == 2 ? [19, 70] : [start % 2 == 0 ? 19 : 21]);
            if (second && perRow == 2)
            {
                if (count == 2)
                {
                    row.Reverse();
                    Array.Reverse(separator);
                }
                else
                {
                    // 最后一行只有一对时，两端保护条对称，按规范右移一个模块代替镜像。
                    row.Insert(0, false);
                    separator = [false, .. separator];
                }
            }
            while (row.Count < columns) row.Add(false);
            Array.Resize(ref separator, columns);
            if (start > 0)
            {
                result.AddRange(Middle(columns));
                result.AddRange(separator);
            }
            Repeat(result, row.ToArray(), 34);
            if (start + count < pairs.Count) result.AddRange(separator);
        }
        return result;
    }

    /// <summary>在定位图案外反色，定位图案的 13 个主模块中仅在空白处交替着色。</summary>
    /// <param name="row">紧邻的实际数据行。</param>
    /// <param name="finders">每个定位图案主区域的起始位置。</param>
    /// <returns>两端各四个模块留空的分隔图案。</returns>
    private static bool[] Separator(IReadOnlyList<bool> row, int[] finders)
    {
        bool[] result = new bool[row.Count];
        for (int i = 4; i < row.Count - 4; i++) result[i] = !row[i];
        foreach (int start in finders)
            for (int i = start + 1; i < start + 13; i++) result[i] &= !result[i - 1];
        return result;
    }

    /// <summary>在两行分隔图案之间插入一行等距单模块细条。</summary>
    /// <param name="width">包括行两端空白的总宽度。</param>
    /// <returns>左右各空出至少四个模块的交替图案。</returns>
    private static bool[] Middle(int width)
    {
        bool[] result = new bool[width];
        for (int i = 5; i < width - 4; i += 2) result[i] = true;
        return result;
    }

    /// <summary>以模块为单位增加同一数据行的高度，避免依赖输出端的非等比拉伸。</summary>
    /// <param name="target">累积的矩阵。</param>
    /// <param name="row">待重复的数据行。</param>
    /// <param name="height">要求的模块高度。</param>
    private static void Repeat(List<bool> target, bool[] row, int height)
    {
        for (int i = 0; i < height; i++) target.AddRange(row);
    }
}

using ArtsReport.Core;
using System.Text;

namespace ArtsReport.Layout.Barcodes;

/// <summary>按 ECC 200 方形及传统矩形规格编码字节，连续数字按两位一组压缩，非 ASCII 明确标记 UTF-8。</summary>
internal static class DataMatrixEncoder
{
    // ISO/IEC 16022。区域数为水平方向计数，传统矩形只有一行区域。
    private static readonly (DataMatrixSymbolSize Format, int Rows, int Columns, int Capacity, int Regions, int Blocks)[] Symbols =
    [
        (DataMatrixSymbolSize.Size8x18, 8, 18, 5, 1, 1),
        (DataMatrixSymbolSize.Size8x32, 8, 32, 10, 2, 1),
        (DataMatrixSymbolSize.Size12x26, 12, 26, 16, 1, 1),
        (DataMatrixSymbolSize.Size12x36, 12, 36, 22, 2, 1),
        (DataMatrixSymbolSize.Size16x36, 16, 36, 32, 2, 1),
        (DataMatrixSymbolSize.Size16x48, 16, 48, 49, 2, 1),
        (DataMatrixSymbolSize.Size10x10, 10, 10, 3, 1, 1),
        (DataMatrixSymbolSize.Size12x12, 12, 12, 5, 1, 1),
        (DataMatrixSymbolSize.Size14x14, 14, 14, 8, 1, 1),
        (DataMatrixSymbolSize.Size16x16, 16, 16, 12, 1, 1),
        (DataMatrixSymbolSize.Size18x18, 18, 18, 18, 1, 1),
        (DataMatrixSymbolSize.Size20x20, 20, 20, 22, 1, 1),
        (DataMatrixSymbolSize.Size22x22, 22, 22, 30, 1, 1),
        (DataMatrixSymbolSize.Size24x24, 24, 24, 36, 1, 1),
        (DataMatrixSymbolSize.Size26x26, 26, 26, 44, 1, 1),
        (DataMatrixSymbolSize.Size32x32, 32, 32, 62, 2, 1),
        (DataMatrixSymbolSize.Size36x36, 36, 36, 86, 2, 1),
        (DataMatrixSymbolSize.Size40x40, 40, 40, 114, 2, 1),
        (DataMatrixSymbolSize.Size44x44, 44, 44, 144, 2, 1),
        (DataMatrixSymbolSize.Size48x48, 48, 48, 174, 2, 1),
        (DataMatrixSymbolSize.Size52x52, 52, 52, 204, 2, 2),
        (DataMatrixSymbolSize.Size64x64, 64, 64, 280, 4, 2),
        (DataMatrixSymbolSize.Size72x72, 72, 72, 368, 4, 4),
        (DataMatrixSymbolSize.Size80x80, 80, 80, 456, 4, 4),
        (DataMatrixSymbolSize.Size88x88, 88, 88, 576, 4, 4),
        (DataMatrixSymbolSize.Size96x96, 96, 96, 696, 4, 4),
        (DataMatrixSymbolSize.Size104x104, 104, 104, 816, 4, 6),
        (DataMatrixSymbolSize.Size120x120, 120, 120, 1050, 6, 6),
        (DataMatrixSymbolSize.Size132x132, 132, 132, 1304, 6, 8),
        (DataMatrixSymbolSize.Size144x144, 144, 144, 1558, 6, 10),
    ];

    /// <summary>根据模板规格及压缩后码字长度选择矩阵。固定规格不足时报告错误，禁止擅自放大。</summary>
    /// <param name="source">含目标尺寸及 GS1 选项的条码。</param>
    /// <param name="value">已求值的原始文本，保留首尾空白和换行。</param>
    /// <param name="columns">含定位边框的实际列数，失败时为零。</param>
    /// <param name="diagnosticMessage">容量或输入格式错误时的说明。</param>
    /// <returns>不含静区的行优先矩阵，失败时为空。</returns>
    internal static List<bool> Encode(BarcodeObject source, string value, out int columns, out string? diagnosticMessage)
    {
        columns = 0;
        DataMatrixSymbolSize format = source.DataMatrixSize;
        bool gs1 = source.Kind == BarcodeKind.Gs1DataMatrix;
        int maximum = Symbols[^1].Capacity;
        if (gs1)
        {
            string? parsed = Gs1Codewords.Parse(value, 2 * (maximum - 1), "GS1 DataMatrix", out diagnosticMessage);
            if (parsed is null) return [];
            value = parsed;
        }
        else if (value.Contains("&1;", StringComparison.Ordinal))
        {
            diagnosticMessage = "Data Matrix 普通文本不接受 FNC1 标记 &1;，请切换至 GS1 DataMatrix 并使用括号式字段。";
            return [];
        }

        diagnosticMessage = $"Data Matrix ECC 200 最多容纳 {maximum} 个数据码字。";
        if (value.Length > 2 * maximum) return [];
        List<byte> data = EncodeBytes(value, gs1);
        if (data.Count > maximum) return [];
        var symbol = Symbols.FirstOrDefault(s => format switch
        {
            DataMatrixSymbolSize.Auto => s.Rows == s.Columns && s.Capacity >= data.Count,
            DataMatrixSymbolSize.Rectangular => s.Rows < s.Columns && s.Capacity >= data.Count,
            _ => s.Format == format
        });
        if (symbol.Capacity < data.Count)
        {
            diagnosticMessage = format == DataMatrixSymbolSize.Rectangular
                ? $"矩形 Data Matrix 最多容纳 49 个数据码字，当前需要 {data.Count} 个。"
                : $"Data Matrix 规格 {format} 无效或容量不足，当前需要 {data.Count} 个数据码字。";
            return [];
        }

        columns = symbol.Columns;
        int capacity = symbol.Capacity;
        if (data.Count < capacity) data.Add(129);
        while (data.Count < capacity)
        {
            int pad = 130 + ((149 * (data.Count + 1)) % 253);
            data.Add((byte)(pad > 254 ? pad - 254 : pad));
        }

        int width = columns - 2 * symbol.Regions;
        int height = symbol.Rows == columns ? width : symbol.Rows - 2;
        int checkLength = ((width * height / 8) - capacity) / symbol.Blocks;
        byte[] words = Protect(data, symbol.Blocks, checkLength);
        diagnosticMessage = null;
        return new DataMatrixPlacement(height, width).Draw(words, symbol.Regions);
    }

    /// <summary>将 ASCII 字节或带 UTF-8 ECI 的扩展字节转换为 ECC 200 ASCII 模式数据码字。</summary>
    /// <param name="text">有初步长度限制的文本。</param>
    /// <param name="gs1">首位和变长字段分隔位置使用 FNC1 码字 232。</param>
    /// <returns>不含填充和纠错的连续码字。</returns>
    private static List<byte> EncodeBytes(string text, bool gs1)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        List<byte> result = new(bytes.Length);
        if (gs1) result.Add(232);
        if (bytes.Length != text.Length) result.AddRange([241, 27]);
        for (int i = 0; i < bytes.Length; i++)
        {
            byte current = bytes[i];
            if (current is >= 48 and <= 57 && i + 1 < bytes.Length && bytes[i + 1] is >= 48 and <= 57)
            {
                result.Add((byte)(130 + ((current - 48) * 10) + (bytes[++i] - 48)));
            }
            else if (gs1 && current == Gs1Codewords.Separator) result.Add(232);
            else if (current <= 127) result.Add((byte)(current + 1));
            else
            {
                result.Add(235);
                result.Add((byte)(current - 127));
            }
        }
        return result;
    }

    /// <summary>间隔抽取各个独立数据块，在原始数据后逐列交错附加纠错码字。</summary>
    /// <param name="data">已填充的数据，按最终放置顺序排列。</param>
    /// <param name="blocks">该规格的交错块数。</param>
    /// <param name="checkLength">每块纠错码字数。</param>
    /// <returns>可按顺序放置的全部码字。</returns>
    private static byte[] Protect(List<byte> data, int blocks, int checkLength)
    {
        BarcodeReedSolomon correction = new(checkLength, 0x12D, 2);
        byte[] words = new byte[data.Count + (blocks * checkLength)];
        data.CopyTo(words);
        for (int block = 0; block < blocks; block++)
        {
            byte[] group = new byte[(data.Count + blocks - 1 - block) / blocks];
            for (int i = 0; i < group.Length; i++) group[i] = data[block + (i * blocks)];
            byte[] check = correction.Remainder(group);
            // 144×144 有八个长块和两个短块，纠错段接续数据段结束时的块序。
            int offset = (block + blocks - (data.Count % blocks)) % blocks;
            for (int i = 0; i < check.Length; i++) words[data.Count + offset + (i * blocks)] = check[i];
        }
        return words;
    }
}

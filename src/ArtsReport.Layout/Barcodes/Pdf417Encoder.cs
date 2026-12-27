using ArtsReport.Core;
using System.Text;

namespace ArtsReport.Layout.Barcodes;

/// <summary>标准 PDF417，采用字节压缩、模 929 的 Reed-Solomon 纠错和三模块行高。</summary>
internal static class Pdf417Encoder
{
    /// <summary>按固定或自动行列排布完整的数据和纠错码字，编码不下时拒绝截断。</summary>
    /// <param name="source">条码模型，含行列约束和纠错等级。</param>
    /// <param name="text">正文，首尾空格参与编码。</param>
    /// <param name="columns">输出的实际模块列数，包含起止条和左右指示码，失败时为零。</param>
    /// <param name="error">约束或容量错误，成功时为空。</param>
    /// <returns>展开行高的黑白模块，按行读取。</returns>
    internal static List<bool> Encode(BarcodeObject source, string text, out int columns, out string? error)
    {
        columns = 0;
        int level = source.Pdf417ErrorCorrection;
        error = "PDF417 纠错等级应为 0 至 8，列数为 1 至 30，行数为 3 至 90，行列取零表示自动。";
        if (level is < 0 or > 8 || source.Pdf417Columns is < 0 or > 30 || source.Pdf417Rows is < 0 or 1 or 2 or > 90) return [];
        int checks = 2 << level;
        error = "PDF417 正文超过字节压缩容量，或指定行列、纠错等级无法容纳数据。";
        if (text.Length > 1108 || Encoding.UTF8.GetByteCount(text) > 1108) return [];
        List<int> words = Compact(text);
        var (width, rows) = SelectSize(source, words.Count + checks);
        if (width == 0) return [];

        int dataCount = width * rows - checks;
        while (words.Count < dataCount) words.Add(900);
        words[0] = dataCount;
        Protect(words, checks);

        columns = 17 * width + 69;
        error = null;
        List<bool> result = new(columns * rows * 3);
        int[] parts = [(rows - 1) / 3, level * 3 + (rows - 1) % 3, width - 1];
        for (int i = 0; i < rows; i++)
        {
            int cluster = i % 3, group = 30 * (i / 3);
            List<bool> row = new(columns);
            Append(row, 0x1FEA8, 17);
            Append(row, Pdf417Patterns.Get(cluster, group + parts[cluster]), 17);
            for (int j = 0; j < width; j++) Append(row, Pdf417Patterns.Get(cluster, words[i * width + j]), 17);
            Append(row, Pdf417Patterns.Get(cluster, group + parts[(cluster + 2) % 3]), 17);
            Append(row, 0x3FA29, 18);
            for (int line = 0; line < 3; line++) result.AddRange(row);
        }
        return result;
    }

    /// <summary>正文起始处留出长度码字。完整六字节组转为五个九百进制码字，其余字节直接输出。</summary>
    /// <param name="text">已经检查长度的字符串。</param>
    /// <returns>未填充、未纠错的数据码字，非 ASCII 时在压缩指令前附加 UTF-8 ECI。</returns>
    private static List<int> Compact(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        List<int> words = [0];
        if (bytes.Length != text.Length) words.AddRange([927, 26]);
        words.Add(bytes.Length % 6 == 0 ? 924 : 901);
        int offset = 0;
        Span<int> group = stackalloc int[5];
        while (offset + 6 <= bytes.Length)
        {
            long value = 0;
            for (int i = 0; i < 6; i++) value = value * 256 + bytes[offset++];
            for (int i = 4; i >= 0; i--)
            {
                group[i] = (int)(value % 900);
                value /= 900;
            }
            foreach (int digit in group) words.Add(digit);
        }
        while (offset < bytes.Length) words.Add(bytes[offset++]);
        return words;
    }

    /// <summary>只枚举能满足显式限制且总码字不超过 928 的布局，自动尺寸优先接近三比一。</summary>
    /// <param name="source">零表示未固定该方向。</param>
    /// <param name="needed">长度、压缩数据和纠错所需的总码字数。</param>
    /// <returns>数据列与行数，无解时返回两个零。</returns>
    private static (int Columns, int Rows) SelectSize(BarcodeObject source, int needed)
    {
        (int Columns, int Rows) best = default;
        double distance = double.PositiveInfinity;
        for (int cols = 1; cols <= 30; cols++)
        {
            if (source.Pdf417Columns > 0 && source.Pdf417Columns != cols) continue;
            int rows = source.Pdf417Rows > 0 ? source.Pdf417Rows : Math.Max(3, (needed + cols - 1) / cols);
            if (rows > 90 || cols * rows < needed || cols * rows > 928) continue;
            double score = Math.Abs((17 * cols + 69) / (3.0 * rows) - 3);
            if (score >= distance) continue;
            best = (cols, rows);
            distance = score;
        }
        return best;
    }

    /// <summary>在素数域中逐项生成纠错多项式，以多项式长除法的负余数补齐校验码字。</summary>
    /// <param name="words">已填充的数据码字，尾部将追加校验。</param>
    /// <param name="count">由模板纠错等级决定的校验长度。</param>
    private static void Protect(List<int> words, int count)
    {
        int[] generator = new int[count + 1];
        generator[0] = 1;
        int root = 1;
        for (int degree = 1; degree <= count; degree++)
        {
            root = root * 3 % 929;
            for (int j = degree; j > 0; j--)
                generator[j] = (generator[j] + (929 - root) * generator[j - 1]) % 929;
        }
        int[] remainder = new int[words.Count + count];
        words.CopyTo(remainder);
        for (int i = 0; i < words.Count; i++)
        {
            int factor = 929 - remainder[i];
            for (int j = 1; j <= count; j++)
                remainder[i + j] = (remainder[i + j] + factor * generator[j]) % 929;
        }
        for (int i = words.Count; i < remainder.Length; i++) words.Add((929 - remainder[i]) % 929);
    }

    /// <summary>按最高位优先追加单个指示符、码字或起止图案。</summary>
    /// <param name="row">尚未按行高重复的模块行。</param>
    /// <param name="pattern">二进制图案。</param>
    /// <param name="length">停止符为 18，其余符号为 17。</param>
    private static void Append(List<bool> row, int pattern, int length)
    {
        for (int bit = length - 1; bit >= 0; bit--) row.Add((pattern & 1 << bit) != 0);
    }
}

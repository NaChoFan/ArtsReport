using System.Globalization;
using System.Text;

namespace ArtsReport.Layout.Barcodes;

/// <summary>按 ISO/IEC 24724 第 7.2.5 节生成扩展型的压缩商品号、通用数据域和补齐位。</summary>
internal static class DataBarExpandedData
{
    private const string AlphaSymbols = "*,-./";
    private const string IsoSymbols = "!\"%&'()*+,-./:;<=>?_";

    /// <summary>将括号式 GS1 数据编码为 3 至 21 个 12 位数据字符，不含符号校验字符。</summary>
    /// <param name="value">带应用标识符的原始数据。</param>
    /// <param name="stacked">每行四个符号字符时，最后一行不能只有一个字符。</param>
    /// <param name="diagnostic">非法字段、无效校验位或容量不足的说明。</param>
    /// <returns>成功返回数据字符数组，失败为空引用。</returns>
    internal static int[]? Create(string value, bool stacked, out string? diagnostic)
    {
        string? data = Gs1Codewords.Parse(value, 74, "GS1 DataBar Expanded", out diagnostic);
        if (data is null) return null;
        StringBuilder bits = new(252);
        int offset = Header(data, bits, out int lengthIndex);
        bool numeric = EncodeGeneral(data[offset..], bits, stacked);
        int length = Capacity(bits.Length, stacked);
        if (length > 252)
        {
            diagnostic = "GS1 DataBar Expanded 压缩后的数据不能超过 252 位，请缩短字段。";
            return null;
        }

        int count = length / 12;
        // 两个可变长度位分别描述含校验字符的总数是否为奇数、是否超过 14 个。
        if (lengthIndex >= 0)
        {
            bits[lengthIndex] = count % 2 == 0 ? '1' : '0';
            bits[lengthIndex + 1] = count >= 14 ? '1' : '0';
        }
        if (numeric) bits.Append("0000");
        while (bits.Length < length) bits.Append("00100");
        int[] result = new int[count];
        for (int i = 0; i < count; i++)
        for (int j = 0; j < 12; j++)
            result[i] = result[i] * 2 + bits[i * 12 + j] - '0';
        return result;
    }

    /// <summary>选择商品号、重量和价格的压缩方法。无法无损压缩的组合继续使用通用数据域。</summary>
    /// <param name="data">已通过字段长度、日期和校验位检查的 GS1 数据。</param>
    /// <param name="bits">输出方法头及其定长部分，首位始终为零，表示无复合码链接。</param>
    /// <param name="lengthIndex">两个长度位的起始位置。定长重量编码返回负一。</param>
    /// <returns>后续通用数据域的首个字符下标。</returns>
    private static int Header(string data, StringBuilder bits, out int lengthIndex)
    {
        if (!data.StartsWith("01", StringComparison.Ordinal))
        {
            lengthIndex = 3;
            bits.Append("00000");
            return 0;
        }
        if (data[2] == '9' && data.Length >= 21)
        {
            string family = data.Substring(16, 3);
            int decimals = data[19] - '0';
            if (family is "310" or "320" && data.Length is 26 or 34 && data[20] == '0' &&
                (data.Length == 26 || data.Substring(26, 2) is "11" or "13" or "15" or "17"))
            {
                lengthIndex = -1;
                int weight = Number(data, 20, 6);
                bool pounds = family == "320";
                if (data.Length == 26 && (!pounds && decimals == 3 && weight <= 32767 ||
                    pounds && (decimals == 2 && weight <= 9999 || decimals == 3 && weight <= 22767)))
                {
                    bits.Append(pounds ? "00101" : "00100");
                    Product(data, bits);
                    Append(bits, weight + (pounds && decimals == 3 ? 10000 : 0), 15);
                }
                else
                {
                    // 年月日编码最大为 38399，38400 专门表示未携带日期。
                    int method = 56 + (pounds ? 1 : 0) + (data.Length == 26 ? 0 : data[27] - '1');
                    Append(bits, method, 8);
                    Product(data, bits);
                    Append(bits, decimals * 100000 + weight, 20);
                    int date = data.Length == 26 ? 38400 :
                        Number(data, 28, 2) * 384 + (Number(data, 30, 2) - 1) * 32 + Number(data, 32, 2);
                    Append(bits, date, 16);
                }
                return data.Length;
            }
            if (family is "392" or "393" && decimals is >= 0 and <= 3)
            {
                lengthIndex = 6;
                bits.Append(family == "392" ? "00110000" : "00110100");
                Product(data, bits);
                Append(bits, decimals, 2);
                if (family == "392") return 20;
                Append(bits, Number(data, 20, 3), 10);
                return 23;
            }
        }
        lengthIndex = 2;
        bits.Append("0100");
        Append(bits, data[2] - '0', 4);
        Product(data, bits);
        return 16;
    }

    /// <summary>将 GTIN 的中间十二位分为四组三位数，省略已验证的末位校验码。</summary>
    /// <param name="data">以应用标识符 01 开头的 GS1 字段。</param>
    /// <param name="bits">追加 40 位商品号数据。</param>
    private static void Product(string data, StringBuilder bits)
    {
        for (int i = 3; i < 15; i += 3) Append(bits, Number(data, i, 3), 10);
    }

    /// <summary>读取已验证的十进制字段片段，避免对每个字段额外分配子字符串。</summary>
    /// <param name="data">解析后的 GS1 数据。</param>
    /// <param name="offset">起始下标。</param>
    /// <param name="length">字段数字个数。</param>
    /// <returns>按不变区域性转换的整数。</returns>
    private static int Number(string data, int offset, int length) => int.Parse(data.AsSpan(offset, length), CultureInfo.InvariantCulture);

    /// <summary>在数字、字母数字和 ISO 646 模式之间切换，编码变长字段的 FNC1 分隔符。</summary>
    /// <param name="data">尚未压缩的 GS1 数据，分隔符为 ASCII 29。</param>
    /// <param name="bits">追加到已写入方法头的位串。</param>
    /// <param name="stacked">计算末位数字可用空间时是否允许增加末行填充。</param>
    /// <returns>是否以数字模式结束，决定补齐前是否需要切换模式。</returns>
    private static bool EncodeGeneral(string data, StringBuilder bits, bool stacked)
    {
        bool numeric = true, iso = false;
        for (int i = 0; i < data.Length; i++)
        {
            char ch = data[i];
            int run = 0;
            while (i + run < data.Length && (char.IsAsciiDigit(data[i + run]) || data[i + run] == Gs1Codewords.Separator)) run++;
            if (numeric)
            {
                if (run >= 2)
                {
                    Append(bits, 8 + 11 * Digit(ch) + Digit(data[++i]), 7);
                    continue;
                }
                if (run == 1 && i + 1 == data.Length)
                {
                    int free = Capacity(bits.Length, stacked) - bits.Length;
                    if (free is >= 4 and <= 6) Append(bits, Digit(ch) + 1, 4);
                    else Append(bits, 8 + 11 * Digit(ch) + 10, 7);
                    continue;
                }
                bits.Append("0000");
                numeric = false;
            }

            if (ch == Gs1Codewords.Separator)
            {
                Append(bits, 15, 5);
                numeric = true;
                iso = false;
                continue;
            }

            if (iso)
            {
                int simple = 0;
                while (simple < 10 && i + simple < data.Length && IsAlpha(data[i + simple])) simple++;
                if (simple == Math.Min(10, data.Length - i) && (run >= 4 || simple >= 5))
                {
                    iso = false;
                    if (run >= 4)
                    {
                        bits.Append("000");
                        numeric = true;
                        i--;
                        continue;
                    }
                    bits.Append("00100");
                }
            }
            else if (!IsAlpha(ch))
            {
                bits.Append("00100");
                iso = true;
            }
            else if (run >= 6 || run >= 4 && i + run == data.Length)
            {
                bits.Append("000");
                numeric = true;
                i--;
                continue;
            }

            if (char.IsAsciiDigit(ch)) Append(bits, ch - 43, 5);
            else if (!iso) Append(bits, char.IsAsciiLetterUpper(ch) ? ch - 33 : 58 + AlphaSymbols.IndexOf(ch), 6);
            else if (char.IsAsciiLetter(ch)) Append(bits, ch - (char.IsAsciiLetterUpper(ch) ? 1 : 7), 7);
            else Append(bits, 232 + IsoSymbols.IndexOf(ch), 8);
        }
        return numeric;
    }

    /// <summary>判断字符能否直接使用字母数字模式，供模式切换时向前查看。</summary>
    /// <param name="ch">已通过 GS1 字符集检查的字符。</param>
    /// <returns>数字、分隔符、大写字母及五种标点返回真。</returns>
    private static bool IsAlpha(char ch) => char.IsAsciiDigit(ch) || char.IsAsciiLetterUpper(ch) ||
        ch == Gs1Codewords.Separator || AlphaSymbols.Contains(ch);

    /// <summary>将数字对中的分隔符映射到第十一个可选值。</summary>
    /// <param name="ch">数字或 FNC1。</param>
    /// <returns>0 到 10 的整数。</returns>
    private static int Digit(char ch) => ch == Gs1Codewords.Separator ? 10 : ch - '0';

    /// <summary>取能容纳数据的最小完整字符数，堆叠时还须为末行保留两个符号字符。</summary>
    /// <param name="used">已经使用的位数。</param>
    /// <param name="stacked">是否按四字符划分多行。</param>
    /// <returns>不含校验字符的数据位总容量。</returns>
    private static int Capacity(int used, bool stacked)
    {
        int count = Math.Max(3, (used + 11) / 12);
        if (stacked && count % 4 == 0) count++;
        return count * 12;
    }

    /// <summary>从高位到低位逐一追加一个固定长度的整数。</summary>
    /// <param name="bits">待追加的位串。</param>
    /// <param name="value">非负码值。</param>
    /// <param name="width">码值占用位数。</param>
    private static void Append(StringBuilder bits, int value, int width)
    {
        for (int i = width - 1; i >= 0; i--) bits.Append(((value >> i) & 1) == 0 ? '0' : '1');
    }
}

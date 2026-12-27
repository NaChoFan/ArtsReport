using System.Text;

namespace ArtsReport.Layout.Barcodes;

/// <summary>处理括号式 GS1 应用标识符与 Code 128 的 FNC1、B/C 码集。只校验字段格式，不替业务系统变更字段值。</summary>
internal static class Gs1Codewords
{
    private const int MaxDataLength = 48;
    private const int Function1 = 102;
    internal const char Separator = '\u001D';

    /// <summary>移除人眼可读的标识符括号，为后续仍有字段的变长字段插入分隔符，并生成带首个 FNC1 的码字。</summary>
    /// <param name="value">形如 (01)09506000134352(10)LOT7(21)SN1 的应用标识符序列。</param>
    /// <param name="diagnosticMessage">未知标识符、字符、长度或分组格式异常的中文说明。</param>
    /// <returns>含起始符和 FNC1 的码字，末尾校验和停止符交给通用 Code 128 实现。失败时为空。</returns>
    internal static List<int>? Create(string value, out string? diagnosticMessage)
    {
        string? data = Parse(value, MaxDataLength, "GS1-128", out diagnosticMessage);
        return data is null ? null : Encode(data);
    }

    /// <summary>解析 GS1 括号式字段串，供不同码制在相同边界补充分隔 FNC1。</summary>
    /// <param name="value">未去除括号和空格的原始文本。</param>
    /// <param name="limit">标识符、正文和分隔符合计的最大长度。</param>
    /// <param name="name">用于报告错误的实际码制。</param>
    /// <param name="diagnosticMessage">首个错误或空。</param>
    /// <returns>以 ASCII 29 表示分隔符的串，失败时为空引用。</returns>
    internal static string? Parse(string value, int limit, string name, out string? diagnosticMessage)
    {
        // 最短字段为两位标识加一位正文，每组只会再有一对括号，限制解析前的输入长度。
        if (value.Length > limit + (limit / 3 * 2))
        {
            diagnosticMessage = $"{name} 含标识符和分隔符最多 {limit} 个数据字符。";
            return null;
        }

        StringBuilder data = new(Math.Min(value.Length, limit));
        int index = 0;
        while (index < value.Length)
        {
            int close = value.IndexOf(')', index);
            if (value[index] != '(' || close - index is < 3 or > 5)
            {
                diagnosticMessage = $"{name} 请使用括号包围应用标识符，例如 (10)LOT7(21)SN1。";
                return null;
            }

            string identifier = value[(index + 1)..close];
            int next = value.IndexOf('(', close + 1);
            if (next < 0) next = value.Length;
            string field = value[(close + 1)..next];
            diagnosticMessage = ValidateField(identifier, field, name, out bool needsSeparator);
            if (diagnosticMessage is not null) return null;
            data.Append(identifier).Append(field);
            if (needsSeparator && next < value.Length) data.Append(Separator);
            if (data.Length > limit)
            {
                diagnosticMessage = $"{name} 含标识符和分隔符最多 {limit} 个数据字符。";
                return null;
            }
            index = next;
        }

        diagnosticMessage = null;
        return data.ToString();
    }

    /// <summary>根据标识符的明确规则检查正文长度与字符集。未知项拒绝编码，避免猜错分隔符位置。</summary>
    /// <param name="identifier">括号中的数字标识。</param>
    /// <param name="field">不含前后标识符的完整字段。</param>
    /// <param name="name">报告错误的码制名称。</param>
    /// <param name="needsSeparator">后面仍有字段时是否要插入 FNC1。</param>
    /// <returns>错误说明或空。字段组合、货币代码表及业务语义由宿主校验。</returns>
    private static string? ValidateField(string identifier, string field, string name, out bool needsSeparator)
    {
        (int min, int max, bool numeric) = identifier switch
        {
            "00" => (18, 18, true),
            "01" or "02" or "03" => (14, 14, true),
            "11" or "12" or "13" or "15" or "16" or "17" => (6, 6, true),
            "20" => (2, 2, true),
            "10" or "21" or "22" or "243" or "254" or "420" or "8002" => (1, 20, false),
            "235" => (1, 28, false),
            "30" or "37" => (1, 8, true),
            "240" or "241" or "250" or "251" or "400" or "401" or "403" => (1, 30, false),
            "242" => (1, 6, true),
            "402" => (17, 17, true),
            "410" or "411" or "412" or "413" or "414" or "415" or "416" or "417" => (13, 13, true),
            ['3', '1', >= '0' and <= '6', >= '0' and <= '5'] => (6, 6, true),
            ['3', '2' or '4' or '6', >= '0' and <= '9', >= '0' and <= '5'] => (6, 6, true),
            ['3', '3' or '5', >= '0' and <= '7', >= '0' and <= '5'] => (6, 6, true),
            ['3', '9', '0' or '2', >= '0' and <= '9'] => (1, 15, true),
            ['3', '9', '1' or '3', >= '0' and <= '9'] => (4, 18, true),
            ['3', '9', '4', >= '0' and <= '3'] => (4, 4, true),
            ['3', '9', '5', >= '0' and <= '5'] => (6, 6, true),
            _ => (0, 0, false),
        };
        // GS1 只有预定义长度表中的标识符可省略分隔符，402、394n、395n 虽为定长也必须分隔。
        needsSeparator = min != max || identifier == "402" || identifier.StartsWith("39", StringComparison.Ordinal);
        if (max == 0) return $"{name} 尚不支持应用标识符 ({identifier})。";
        if (field.Length < min || field.Length > max) return $"{name} ({identifier}) 的数据长度应为 {min} 至 {max} 位。";
        if (numeric && !field.All(char.IsAsciiDigit)) return $"{name} ({identifier}) 仅接受十进制数字。";
        if (identifier is "00" or "01" or "02" or "03" or "402" || identifier.StartsWith("41", StringComparison.Ordinal))
        {
            // 有些压缩方法省略校验位，扫码器会重算。所有载体须在压缩前拒绝错误号码。
            _ = RetailBarcodeEncoder.CompleteGtin(field, max, $"{name} ({identifier})", out string? error);
            if (error is not null) return error;
        }
        if (identifier is "11" or "12" or "13" or "15" or "16" or "17")
        {
            int year = 2000 + (field[0] - '0') * 10 + field[1] - '0';
            int month = (field[2] - '0') * 10 + field[3] - '0';
            int day = (field[4] - '0') * 10 + field[5] - '0';
            // 这些 AI 均允许日为 00 表示未指明具体日期。保留原文，由宿主执行所属行业的额外约束。
            if (month is < 1 or > 12 || day > DateTime.DaysInMonth(year, month))
                return $"{name} ({identifier}) 需要合法的 YYMMDD 日期，日可为 00。";
        }
        // 括号留给人眼可读格式；直接输入控制字符或空格会改变字段含义，须拒绝。
        if (!numeric && field.Any(c => !char.IsAsciiLetterOrDigit(c) && !"!\"%&'*+,-./:;<=>?_".Contains(c)))
            return $"{name} ({identifier}) 包含不支持的字符。";
        return null;
    }

    /// <summary>用动态规划选择码字较少的编码路径。B 每次一字符，C 每次一对数字，两个码集都能直接输出 FNC1。</summary>
    /// <param name="data">已去掉括号并以 ASCII 29 标记内部 FNC1 位置的字段串。</param>
    /// <returns>起始符、强制首位 FNC1 及分隔符、数据与必要的码集切换码字。</returns>
    private static List<int> Encode(string data)
    {
        int[] b = new int[data.Length + 1];
        int[] c = new int[data.Length + 1];
        for (int i = data.Length - 1; i >= 0; i--)
        {
            // b[i]、c[i] 表示在该处用指定码集消费一项所需的总成本，切换到下一个码集另加一个码字。
            b[i] = 1 + Math.Min(b[i + 1], 1 + c[i + 1]);
            if (data[i] == Separator) c[i] = 1 + Math.Min(c[i + 1], 1 + b[i + 1]);
            else if (i + 1 < data.Length && char.IsAsciiDigit(data[i]) && char.IsAsciiDigit(data[i + 1]))
                c[i] = 1 + Math.Min(c[i + 2], 1 + b[i + 2]);
            else c[i] = int.MaxValue / 2;
        }

        bool numeric = c[0] <= b[0];
        List<int> words = [numeric ? 105 : 104, Function1];
        int index = 0;
        while (index < data.Length)
        {
            if (numeric && b[index] + 1 < c[index])
            {
                words.Add(100);
                numeric = false;
            }
            else if (!numeric && c[index] + 1 < b[index])
            {
                words.Add(99);
                numeric = true;
            }

            if (data[index] == Separator)
            {
                words.Add(Function1);
                index++;
            }
            else if (numeric)
            {
                words.Add(((data[index] - '0') * 10) + data[index + 1] - '0');
                index += 2;
            }
            else words.Add(data[index++] - 32);
        }
        return words;
    }
}

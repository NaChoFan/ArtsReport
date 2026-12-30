using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Layout.Barcodes;

/// <summary>共享 EAN/UPC 数字图案、GTIN 校验和附加码奇偶选择规则。</summary>
internal static class RetailBarcodeEncoder
{
    private static readonly string[] EanLeftOdd =
    [
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011",
    ];

    private static readonly string[] EanLeftEven =
    [
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111",
    ];

    private static readonly string[] EanRight =
    [
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100",
    ];

    private static readonly string[] EanParity =
    [
        "OOOOOO", "OOEOEE", "OOEEOE", "OOEEEO", "OEOOEE",
        "OEEOOE", "OEEEOO", "OEOEOE", "OEOEEO", "OEEOEO",
    ];

    private static readonly string[] UpcE0Parity =
    [
        "EEEOOO", "EEOEOO", "EEOOEO", "EEOOOE", "EOEEOO",
        "EOOEEO", "EOOOEE", "EOEOEO", "EOEOOE", "EOOEOE",
    ];

    private static readonly string[] Supplement5Parity =
    [
        "EEOOO", "EOEOO", "EOOEO", "EOOOE", "OEEOO",
        "OOEEO", "OOOEE", "OEOEO", "OEOOE", "OOEOE",
    ];

    /// <summary>按选定码制校验原值，并返回不包含静区的一维模块。</summary>
    /// <param name="kind">商品码或附加码类型。</param>
    /// <param name="value">去除首尾空白的正文。</param>
    /// <param name="diagnosticMessage">值不适合该码制时返回中文原因，成功时为空。</param>
    /// <returns>从左到右的深浅模块。失败时为空，不删除非法字符后继续编码。</returns>
    internal static List<bool> Encode(BarcodeKind kind, string value, out string? diagnosticMessage)
    {
        string? pattern = kind switch
        {
            BarcodeKind.UpcE0 => UpcE(value, '0', out diagnosticMessage),
            BarcodeKind.UpcE1 => UpcE(value, '1', out diagnosticMessage),
            BarcodeKind.Supplement2 => Supplement(value, 2, out diagnosticMessage),
            BarcodeKind.Supplement5 => Supplement(value, 5, out diagnosticMessage),
            BarcodeKind.Ean8 => Ean(CompleteGtin(value, 8, "EAN-8", out diagnosticMessage)),
            BarcodeKind.Ean13 => Ean(CompleteGtin(value, 13, "EAN-13", out diagnosticMessage)),
            BarcodeKind.UpcA => Ean(CompleteGtin(value, 12, "UPC-A", out diagnosticMessage)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "该类型不属于 EAN/UPC 商品码。"),
        };
        return pattern is null ? [] : pattern.Select(bit => bit == '1').ToList();
    }

    /// <summary>缺少末位时自动计算 GTIN 校验码，传入完整号码时验证末位，不修改错误号码。</summary>
    /// <param name="value">待编码的正文或完整号码。</param>
    /// <param name="length">包括校验位的目标位数。</param>
    /// <param name="name">向用户显示的码制名称。</param>
    /// <param name="diagnosticMessage">长度、数字集或校验错误的说明。</param>
    /// <returns>完整 GTIN，失败时为空。</returns>
    internal static string? CompleteGtin(string value, int length, string name, out string? diagnosticMessage)
    {
        if ((value.Length != length - 1 && value.Length != length) || !value.All(char.IsAsciiDigit))
        {
            diagnosticMessage = $"{name} 需要 {length - 1} 或 {length} 位数字。";
            return null;
        }

        char check = GetCheckDigit(value.AsSpan(0, length - 1));
        if (value.Length == length && value[^1] != check)
        {
            diagnosticMessage = $"{name} 第 {length} 位校验码错误，应为 {check}。";
            return null;
        }
        diagnosticMessage = null;
        return value.Length == length ? value : value + check;
    }

    /// <summary>从右端开始以 3、1 交替加权，取和到下一个 10 倍数的差值。</summary>
    /// <param name="body">已经验证为 ASCII 数字的无校验位正文。</param>
    /// <returns>单个十进制校验字符。</returns>
    private static char GetCheckDigit(ReadOnlySpan<char> body)
    {
        int sum = 0;
        for (int i = 0; i < body.Length; i++) sum += (body[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        return (char)('0' + ((10 - (sum % 10)) % 10));
    }

    /// <summary>生成左右两段等长的商品码。UPC-A 的布局与首位为零的 EAN-13 相同。</summary>
    /// <param name="digits">已完成校验的 8、12 或 13 位数字，空表示验证未通过。</param>
    /// <returns>含起止和中心保护条的模式，输入无效时为空。</returns>
    private static string? Ean(string? digits)
    {
        if (digits is null) return null;
        int start = digits.Length == 13 ? 1 : 0;
        int middle = start + (digits.Length / 2);
        string parity = start == 1 ? EanParity[digits[0] - '0'] : EanParity[0];
        StringBuilder pattern = new("101");
        for (int i = start; i < middle; i++) pattern.Append(LeftDigit(digits[i], parity[i - start] == 'E'));
        pattern.Append("01010");
        for (int i = middle; i < digits.Length; i++) pattern.Append(EanRight[digits[i] - '0']);
        return pattern.Append("101").ToString();
    }

    /// <summary>先展开 UPC-E 压缩数字得到 UPC-A 校验位，再用六位奇偶组合表示号码系统和校验位。</summary>
    /// <param name="value">六位正文，允许显式带系统前缀或同时提供末位校验码。</param>
    /// <param name="system">UPC-E0 为 0，UPC-E1 为 1。</param>
    /// <param name="diagnosticMessage">长度、系统号或校验错误的说明。</param>
    /// <returns>51 个模块的图案，输入有误时为空。</returns>
    private static string? UpcE(string value, char system, out string? diagnosticMessage)
    {
        if (value.Length is < 6 or > 8 || !value.All(char.IsAsciiDigit) || (value.Length > 6 && value[0] != system))
        {
            diagnosticMessage = $"UPC-E{system} 需要六位数字正文，或以 {system} 开头的七至八位数字。";
            return null;
        }

        string body = value.Length == 6 ? value : value.Substring(1, 6);
        char check = CompleteUpcE(body, system)[^1];
        if (value.Length == 8 && value[^1] != check)
        {
            diagnosticMessage = $"UPC-E{system} 第 8 位校验码错误，应为 {check}。";
            return null;
        }

        diagnosticMessage = null;
        string parity = UpcE0Parity[check - '0'];
        StringBuilder pattern = new("101");
        for (int i = 0; i < body.Length; i++)
        {
            // 系统 1 使用系统 0 的相反奇偶组合。
            pattern.Append(LeftDigit(body[i], (parity[i] == 'E') ^ (system == '1')));
        }
        return pattern.Append("010101").ToString();
    }

    /// <summary>将六位数字正文还原为带系统前缀和校验位的可读号码。</summary>
    /// <param name="body">已经验证的六位数字。</param>
    /// <param name="system">号码系统 0 或 1。</param>
    /// <returns>完整的 UPC-E 标注。</returns>
    internal static string CompleteUpcE(string body, char system)
    {
        string expanded = body[5] switch
        {
            '0' or '1' or '2' => $"{system}{body[..2]}{body[5]}0000{body[2..5]}",
            '3' => $"{system}{body[..3]}00000{body[3..5]}",
            '4' => $"{system}{body[..4]}00000{body[4]}",
            _ => $"{system}{body[..5]}0000{body[5]}",
        };
        return $"{system}{body}{GetCheckDigit(expanded)}";
    }

    /// <summary>按两位除四余数或五位交替加权和选择附加码的奇偶图案。</summary>
    /// <param name="value">附加码正文，前导零参与编码。</param>
    /// <param name="length">固定为 2 或 5，按模板码制决定。</param>
    /// <param name="diagnosticMessage">长度或数字集错误的说明。</param>
    /// <returns>不含主码、主码间距或静区的附加码，失败时为空。</returns>
    private static string? Supplement(string value, int length, out string? diagnosticMessage)
    {
        if (value.Length != length || !value.All(char.IsAsciiDigit))
        {
            diagnosticMessage = $"附加码需要 {length} 位数字。";
            return null;
        }

        diagnosticMessage = null;
        int sum = 0;
        for (int i = 0; i < length; i++) sum += (value[i] - '0') * (i % 2 == 0 ? 3 : 9);
        string parity = length == 2
            ? ((((value[0] - '0') * 10) + value[1] - '0') % 4) switch { 0 => "OO", 1 => "OE", 2 => "EO", _ => "EE" }
            : Supplement5Parity[sum % 10];
        StringBuilder pattern = new("1011");
        for (int i = 0; i < length; i++)
        {
            if (i > 0) pattern.Append("01");
            pattern.Append(LeftDigit(value[i], parity[i] == 'E'));
        }
        return pattern.ToString();
    }

    /// <summary>从共用的左侧数字表选择 L 或 G 码字。</summary>
    /// <param name="digit">已经过校验的 ASCII 数字。</param>
    /// <param name="even">为真使用 G 偶校验图案，否则使用 L 奇校验图案。</param>
    /// <returns>固定七个模块的位串。</returns>
    private static string LeftDigit(char digit, bool even) => (even ? EanLeftEven : EanLeftOdd)[digit - '0'];
}

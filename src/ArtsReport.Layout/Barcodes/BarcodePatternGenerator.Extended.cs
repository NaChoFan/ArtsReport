using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class BarcodePatternGenerator
{
    private static readonly string[] ItfPatterns =
    [
        "nnwwn", "wnnnw", "nwnnw", "wwnnn", "nnwnw",
        "wnwnn", "nwwnn", "nnnww", "wnnwn", "nwnwn",
    ];

    private static readonly Dictionary<char, string> CodabarPatterns = new()
    {
        ['0'] = "nnnnnww", ['1'] = "nnnnwwn", ['2'] = "nnnwnnw", ['3'] = "wwnnnnn",
        ['4'] = "nnwnnwn", ['5'] = "wnnnnwn", ['6'] = "nwnnnnw", ['7'] = "nwnnwnn",
        ['8'] = "nwwnnnn", ['9'] = "wnnwnnn", ['-'] = "nnnwwnn", ['$'] = "nnwwnnn",
        [':'] = "wnnnwnw", ['/'] = "wnwnnnw", ['.'] = "wnwnwnn", ['+'] = "nnwnwnw",
        ['A'] = "nnwwnwn", ['B'] = "nwnwnnw", ['C'] = "nnnwnww", ['D'] = "nnnwwwn",
    };

    private const string Code93Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%abcd";

    private static readonly string[] Code93Patterns =
    [
        "100010100", "101001000", "101000100", "101000010", "100101000", "100100100", "100100010", "101010000",
        "100010010", "100001010", "110101000", "110100100", "110100010", "110010100", "110010010", "110001010",
        "101101000", "101100100", "101100010", "100110100", "100011010", "101011000", "101001100", "101000110",
        "100101100", "100010110", "110110100", "110110010", "110101100", "110100110", "110010110", "110011010",
        "101101100", "101100110", "100110110", "100111010", "100101110", "111010100", "111010010", "111001010",
        "101101110", "101110110", "110101110", "100100110", "111011010", "111010110", "100110010",
    ];

    /// <summary>按单轨 Pharmacode 的奇偶规则由低位向高位取出窄条和宽条，再翻转到从左向右的输出顺序。</summary>
    /// <param name="value">用 ASCII 数字表示的整数，常规范围为 3 至 131070。</param>
    /// <param name="extended">仅当明确启用旧宿主扩展时允许最多八位的样张。</param>
    /// <param name="diagnosticMessage">输入无效时说明允许的范围，成功时为空。</param>
    /// <returns>窄条、间隙、宽条的相对宽度分别为 1、2、3 个模块，失败返回空序列。</returns>
    private static List<bool> CreatePharmacodeModules(string value, bool extended, out string? diagnosticMessage)
    {
        if (!value.All(char.IsAsciiDigit) ||
            !int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) ||
            number < 3 || number > (extended ? 99999999 : 131070))
        {
            diagnosticMessage = "Pharmacode 需要 3 至 131070 的十进制整数。";
            return [];
        }

        diagnosticMessage = null;
        List<bool> modules = [];
        while (number > 0)
        {
            if (modules.Count > 0) modules.AddRange([false, false]);
            bool wide = number % 2 == 0;
            modules.Add(true);
            if (wide) modules.AddRange([true, true]);
            number = (number - (wide ? 2 : 1)) / 2;
        }

        modules.Reverse();
        return modules;
    }

    /// <summary>生成交叉 25 码（Interleaved 2 of 5）模块序列，要求偶数位数字。</summary>
    private static List<bool> CreateInterleaved2Of5Modules(string value, out string? diagnosticMessage)
    {
        diagnosticMessage = null;
        if (value.Any(c => !char.IsAsciiDigit(c)))
        {
            diagnosticMessage = "Interleaved 2 of 5 仅支持数字字符。";
            return [];
        }

        string digits = value.Length % 2 == 0 ? value : "0" + value;
        List<bool> modules = [true, false, true, false];
        for (int pair = 0; pair < digits.Length; pair += 2)
        {
            string bars = ItfPatterns[digits[pair] - '0'];
            string spaces = ItfPatterns[digits[pair + 1] - '0'];
            for (int i = 0; i < 5; i++)
            {
                int barWidth = bars[i] == 'w' ? 3 : 1;
                for (int w = 0; w < barWidth; w++) modules.Add(true);
                int spaceWidth = spaces[i] == 'w' ? 3 : 1;
                for (int w = 0; w < spaceWidth; w++) modules.Add(false);
            }
        }

        modules.AddRange([true, true, false, true]);
        return modules;
    }

    /// <summary>生成 Codabar 库德巴码模块序列，未显式提供 A-D 起止符时自动补 A...A。</summary>
    private static List<bool> CreateCodabarModules(string value, out string? diagnosticMessage)
    {
        diagnosticMessage = null;
        string upper = value.ToUpperInvariant();
        if (upper.Any(c => !CodabarPatterns.ContainsKey(c)))
        {
            diagnosticMessage = "Codabar 仅支持 0-9、- $ : / . + 以及 A-D 起止符。";
            return [];
        }

        bool hasStart = upper[0] is 'A' or 'B' or 'C' or 'D';
        bool hasStop = upper.Length >= 2 && upper[^1] is 'A' or 'B' or 'C' or 'D';
        string encoded = (hasStart && hasStop) ? upper : $"A{upper}A";

        List<bool> modules = [];
        for (int index = 0; index < encoded.Length; index++)
        {
            string pattern = CodabarPatterns[encoded[index]];
            for (int i = 0; i < pattern.Length; i++)
            {
                bool isBar = i % 2 == 0;
                int width = pattern[i] == 'w' ? 3 : 1;
                for (int w = 0; w < width; w++) modules.Add(isBar);
            }

            if (index < encoded.Length - 1) modules.Add(false);
        }

        return modules;
    }

    /// <summary>生成 Code 93 模块序列（自动附加 Mod-47 C 和 K 双校验符）。</summary>
    private static List<bool> CreateCode93Modules(string value, out string? diagnosticMessage)
    {
        diagnosticMessage = null;
        string upper = value.ToUpperInvariant();
        List<int> indices = [];
        foreach (char ch in upper)
        {
            int idx = Code93Alphabet.IndexOf(ch);
            if (idx < 0 || idx > 42)
            {
                diagnosticMessage = "Code 93 支持 0-9、A-Z、空格以及 - . $ / + %。";
                return [];
            }

            indices.Add(idx);
        }

        int checkC = ComputeCode93Check(indices, 20);
        indices.Add(checkC);
        int checkK = ComputeCode93Check(indices, 15);
        indices.Add(checkK);

        List<bool> modules = [];
        AppendBinaryPattern(modules, "101011110");
        foreach (int idx in indices) AppendBinaryPattern(modules, Code93Patterns[idx]);
        AppendBinaryPattern(modules, "101011110");
        modules.Add(true);
        return modules;
    }

    private static int ComputeCode93Check(List<int> indices, int maxWeight)
    {
        int sum = 0;
        int weight = 1;
        for (int i = indices.Count - 1; i >= 0; i--)
        {
            sum += indices[i] * weight;
            weight = weight == maxWeight ? 1 : weight + 1;
        }

        return sum % 47;
    }

    private static void AppendBinaryPattern(List<bool> modules, string binary)
    {
        foreach (char ch in binary) modules.Add(ch == '1');
    }
}

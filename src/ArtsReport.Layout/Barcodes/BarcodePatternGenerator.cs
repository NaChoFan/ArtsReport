using ArtsReport.Core;
using ArtsReport.Layout.Barcodes;

namespace ArtsReport.Layout;

/// <summary>
/// 提供设计器生产第一版使用的条码模块生成能力。
/// </summary>
internal static partial class BarcodePatternGenerator
{
    private static readonly string[] Code128Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312",
        "132212", "221213", "221312", "231212", "112232", "122132", "122231", "113222",
        "123122", "123221", "223211", "221132", "221231", "213212", "223112", "312131",
        "311222", "321122", "321221", "312212", "322112", "322211", "212123", "212321",
        "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121",
        "313121", "211331", "231131", "213113", "213311", "213131", "311123", "311321",
        "331121", "312113", "312311", "332111", "314111", "221411", "431111", "111224",
        "111422", "121124", "121421", "141122", "141221", "112214", "112412", "122114",
        "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112",
        "421211", "212141", "214121", "412121", "111143", "111341", "131141", "114113",
        "114311", "411113", "411311", "113141", "114131", "311141", "411131", "211412",
        "211214", "211232", "2331112",
    ];

    private static readonly Dictionary<char, string> Code39Patterns = new()
    {
        ['0'] = "nnnwwnwnn",
        ['1'] = "wnnwnnnnw",
        ['2'] = "nnwwnnnnw",
        ['3'] = "wnwwnnnnn",
        ['4'] = "nnnwwnnnw",
        ['5'] = "wnnwwnnnn",
        ['6'] = "nnwwwnnnn",
        ['7'] = "nnnwnnwnw",
        ['8'] = "wnnwnnwnn",
        ['9'] = "nnwwnnwnn",
        ['A'] = "wnnnnwnnw",
        ['B'] = "nnwnnwnnw",
        ['C'] = "wnwnnwnnn",
        ['D'] = "nnnnwwnnw",
        ['E'] = "wnnnwwnnn",
        ['F'] = "nnwnwwnnn",
        ['G'] = "nnnnnwwnw",
        ['H'] = "wnnnnwwnn",
        ['I'] = "nnwnnwwnn",
        ['J'] = "nnnnwwwnn",
        ['K'] = "wnnnnnnww",
        ['L'] = "nnwnnnnww",
        ['M'] = "wnwnnnnwn",
        ['N'] = "nnnnwnnww",
        ['O'] = "wnnnwnnwn",
        ['P'] = "nnwnwnnwn",
        ['Q'] = "nnnnnnwww",
        ['R'] = "wnnnnnwwn",
        ['S'] = "nnwnnnwwn",
        ['T'] = "nnnnwnwwn",
        ['U'] = "wwnnnnnnw",
        ['V'] = "nwwnnnnnw",
        ['W'] = "wwwnnnnnn",
        ['X'] = "nwnnwnnnw",
        ['Y'] = "wwnnwnnnn",
        ['Z'] = "nwwnwnnnn",
        ['-'] = "nwnnnnwnw",
        ['.'] = "wwnnnnwnn",
        [' '] = "nwwnnnwnn",
        ['$'] = "nwnwnwnnn",
        ['/'] = "nwnwnnnwn",
        ['+'] = "nwnnnwnwn",
        ['%'] = "nnnwnwnwn",
        ['*'] = "nwnnwnwnn",
    };

    /// <summary>
    /// 生成条码模块序列。
    /// </summary>
    /// <param name="source">条码模型及编码设置。</param>
    /// <param name="value">条码值。</param>
    /// <returns>独立的最终内容，包含模块、可选宽度和失败诊断。</returns>
    public static BarcodeLayoutContent CreateContent(BarcodeObject source, string value)
    {
        string? diagnosticMessage = null;
        // 二维条码的首尾空格和换行可能是结构化载荷的一部分（例如 vCard 结束符）。
        bool matrix = BarcodeModuleMetrics.IsMatrixKind(source.Kind);
        int columns = 0;
        string normalizedValue = matrix || source.Kind is BarcodeKind.Gs1Code128 or BarcodeKind.Gs1DataBar
            or BarcodeKind.Gs1DataBarExpanded or BarcodeKind.Gs1DataBarLimited || (source.Kind == BarcodeKind.Code39 && !source.Code39Trim)
            ? value : value.Trim();
        List<double>? widths = source.Kind == BarcodeKind.Code39 && source.Code39WideBarRatio != 3 ? [] : null;
        List<bool> modules;
        // 旧宿主可将输入末位视为待重新计算的槽位。只在显式启用时使用，不能改变通常的严格校验。
        if (source.RecalculateCheckDigit && normalizedValue.Length > 0 && normalizedValue.All(char.IsAsciiDigit))
        {
            int digits = source.Kind switch
            {
                BarcodeKind.Ean8 => 7, BarcodeKind.UpcA => 11, BarcodeKind.Ean13 => 12, BarcodeKind.Itf14 => 13,
                _ => 0,
            };
            if (digits > 0 && normalizedValue.Length <= digits + 1)
            {
                string body = normalizedValue.PadLeft(digits, '0')[..digits];
                normalizedValue = RetailBarcodeEncoder.CompleteGtin(body, digits + 1, source.Kind.ToString(), out _)!;
                value = normalizedValue;
            }
            if (source.Kind is BarcodeKind.UpcE0 or BarcodeKind.UpcE1 && normalizedValue.Length is 6 or 7)
            {
                char system = source.Kind == BarcodeKind.UpcE0 ? '0' : '1';
                string body = normalizedValue.Length == 7 && normalizedValue[0] == system ? normalizedValue[1..] : normalizedValue[..6];
                value = normalizedValue = RetailBarcodeEncoder.CompleteUpcE(body, system);
            }
        }
        if (normalizedValue.Length == 0 || source.Kind != BarcodeKind.Code39 && string.IsNullOrWhiteSpace(normalizedValue))
        {
            diagnosticMessage = "条码值不能为空。";
            modules = [];
        }
        else modules = source.Kind switch
        {
            BarcodeKind.Code39 => CreateCode39Modules(normalizedValue, source, widths, out diagnosticMessage),
            BarcodeKind.Code128 => CreateCode128Modules(normalizedValue, out diagnosticMessage),
            BarcodeKind.Gs1Code128 => Gs1Codewords.Create(normalizedValue, out diagnosticMessage) is { } words
                ? CompleteCode128(words) : [],
            BarcodeKind.QrCode => QrEncoder.Encode(normalizedValue, source.QrErrorCorrection, out diagnosticMessage),
            BarcodeKind.DataMatrix or BarcodeKind.Gs1DataMatrix =>
                DataMatrixEncoder.Encode(source, normalizedValue, out columns, out diagnosticMessage),
            BarcodeKind.Pdf417 => Pdf417Encoder.Encode(source, normalizedValue, out columns, out diagnosticMessage),
            BarcodeKind.Gs1DataBar or BarcodeKind.Gs1DataBarLimited or BarcodeKind.Gs1DataBarTruncated
                or BarcodeKind.Gs1DataBarStacked or BarcodeKind.Gs1DataBarStackedOmnidirectional =>
                DataBarEncoder.Encode(source.Kind, normalizedValue, out columns, out diagnosticMessage),
            BarcodeKind.Gs1DataBarExpanded or BarcodeKind.Gs1DataBarExpandedStacked =>
                DataBarExpanded.Encode(normalizedValue, matrix, out columns, out diagnosticMessage),
            BarcodeKind.Ean8 or BarcodeKind.Ean13 or BarcodeKind.UpcA or BarcodeKind.UpcE0 or BarcodeKind.UpcE1
                or BarcodeKind.Supplement2 or BarcodeKind.Supplement5 =>
                RetailBarcodeEncoder.Encode(source.Kind, normalizedValue, out diagnosticMessage),
            BarcodeKind.Itf14 => RetailBarcodeEncoder.CompleteGtin(normalizedValue, 14, "ITF-14", out diagnosticMessage) is string gtin
                ? CreateInterleaved2Of5Modules(gtin, out diagnosticMessage) : [],
            BarcodeKind.Pharmacode => CreatePharmacodeModules(normalizedValue, source.ExtendedPharmacode, out diagnosticMessage),
            BarcodeKind.Interleaved2Of5 => CreateInterleaved2Of5Modules(normalizedValue, out diagnosticMessage),
            BarcodeKind.Codabar => CreateCodabarModules(normalizedValue, out diagnosticMessage),
            BarcodeKind.Code93 => CreateCode93Modules(normalizedValue, out diagnosticMessage),
            _ => [],
        };
        if (modules.Count == 0 && diagnosticMessage is null) diagnosticMessage = $"{source.Kind} 需要宿主条码编码器。";
        return new() { Kind = source.Kind, Value = value, Angle = source.Angle, ShowText = source.ShowText, Modules = modules, ModuleWidths = widths,
            MatrixSize = source.Kind == BarcodeKind.QrCode ? (int)Math.Sqrt(modules.Count) : columns, DiagnosticMessage = diagnosticMessage };
    }

    private static List<bool> CreateCode128Modules(string value, out string? diagnosticMessage)
    {
        diagnosticMessage = null;

        if (value.Any(character => character < 32 || character > 126))
        {
            diagnosticMessage = "Code128-B 当前支持 ASCII 32-126 的常用业务字符。";
            return [];
        }

        List<int> codewords = [104];

        foreach (char character in value)
        {
            codewords.Add(character - 32);
        }

        return CompleteCode128(codewords);
    }

    /// <summary>普通 Code 128 和 GS1-128 共用模 103 校验、停止符和模块图案，调用者负责起始码集和功能码字。</summary>
    /// <param name="codewords">当前符号独占的非空码字集合，就地追加符号校验和停止码字。</param>
    /// <returns>从左至右包含起止符和校验位的一维模块。</returns>
    private static List<bool> CompleteCode128(List<int> codewords)
    {
        int checksum = codewords[0];

        for (int index = 1; index < codewords.Count; index++)
        {
            checksum += codewords[index] * index;
        }

        codewords.Add(checksum % 103);
        codewords.Add(106);

        List<bool> modules = [];

        foreach (int codeword in codewords)
        {
            AppendCode128Pattern(modules, Code128Patterns[codeword]);
        }

        return modules;
    }

    private static void AppendCode128Pattern(List<bool> modules, string pattern)
    {
        bool isBar = true;

        foreach (char widthCharacter in pattern)
        {
            int width = widthCharacter - '0';

            for (int index = 0; index < width; index++)
            {
                modules.Add(isBar);
            }

            isBar = !isBar;
        }
    }

    private static List<bool> CreateCode39Modules(string value, BarcodeObject source, List<double>? widths, out string? diagnosticMessage)
    {
        diagnosticMessage = null;
        string normalizedValue = value.ToUpperInvariant();

        if (value.Any(character => character > 127) || normalizedValue.Any(character => character == '*' || !Code39Patterns.ContainsKey(character)))
        {
            // 医疗/业务编码不能删掉未知字符后打印另一串有效编码，*仅用于起止符，不能出现在数据中。
            diagnosticMessage = "Code39 仅支持数字、大写字母、空格和 - . $ / + %，数据不能包含起止符*。";
            return [];
        }

        if (normalizedValue.Length == 0)
        {
            return [];
        }

        List<bool> modules = [];
        if (source.Code39CalculateChecksum)
        {
            const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
            int checksum = 0;
            // 每次取模避免长业务值累积溢出；校验字符只进入编码，不篡改宿主最终显示值。
            foreach (char character in normalizedValue) checksum = (checksum + alphabet.IndexOf(character)) % 43;
            normalizedValue += alphabet[checksum];
        }
        string encoded = $"*{normalizedValue}*";

        foreach (char character in encoded)
        {
            AppendCode39Character(modules, Code39Patterns[character], widths, source.Code39WideBarRatio);
            modules.Add(false);
            widths?.Add(1);
        }

        return modules;
    }

    private static void AppendCode39Character(List<bool> modules, string pattern, List<double>? widths, double wideBarRatio)
    {
        for (int index = 0; index < pattern.Length; index++)
        {
            bool isBar = index % 2 == 0;
            if (widths is not null)
            {
                modules.Add(isBar); widths.Add(pattern[index] == 'w' ? wideBarRatio : 1); continue;
            }
            int width = pattern[index] == 'w' ? 3 : 1;

            for (int moduleIndex = 0; moduleIndex < width; moduleIndex++)
            {
                modules.Add(isBar);
            }
        }
    }
}

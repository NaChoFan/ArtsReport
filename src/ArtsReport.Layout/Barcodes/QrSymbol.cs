using ArtsReport.Core;

namespace ArtsReport.Layout.Barcodes;

/// <summary>按 QR Model 2 的版本和纠错等级确定字节模式容量、分块和定位图案。</summary>
/// <param name="Version">版本号，范围为 1 至 40。</param>
/// <param name="BlockCount">需要分别生成纠错码的块数。</param>
/// <param name="EcCodewordsPerBlock">每个块的纠错码字数。</param>
internal readonly record struct QrSymbol(int Version, int BlockCount, int EcCodewordsPerBlock)
{
    // ISO/IEC 18004 Model 2 码字总数、块数和每块纠错码字数。行按 L/M/Q/H 排列，列从版本 1 开始。
    // 两组数据块的长度最多差 1，用整除和余数推导，避免几份容量表相互矛盾。
    private static readonly int[] TotalCodewords =
    [
        26, 44, 70, 100, 134, 172, 196, 242, 292, 346, 404, 466, 532, 581, 655, 733, 815, 901, 991, 1085,
        1156, 1258, 1364, 1474, 1588, 1706, 1828, 1921, 2051, 2185, 2323, 2465, 2611, 2761, 2876, 3034, 3196, 3362, 3532, 3706,
    ];

    private static readonly byte[][] Blocks =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    private static readonly byte[][] CorrectionLengths =
    [
        [7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];

    /// <summary>获取每边模块数，不包含外部静区。</summary>
    internal int MatrixSize => 17 + (Version * 4);

    /// <summary>获取可写入的数据码字总数，含模式、长度、可选 ECI 和填充位。</summary>
    internal int TotalDataCodewords => TotalCodewords[Version - 1] - (BlockCount * EcCodewordsPerBlock);

    /// <summary>按 UTF-8 实际字节数选择容量足够的最小版本，未知纠错等级和超长载荷直接返回诊断。</summary>
    /// <param name="byteCount">不含头部的 UTF-8 字节数。</param>
    /// <param name="useEci">非 ASCII 内容需要额外的 12 位 UTF-8 编码标识。</param>
    /// <param name="level">模板声明的纠错等级。</param>
    /// <param name="diagnosticMessage">失败原因，成功时为空。</param>
    /// <returns>匹配的版本参数，失败时为空。</returns>
    internal static QrSymbol? Select(int byteCount, bool useEci, QrErrorCorrectionLevel level, out string? diagnosticMessage)
    {
        int row = (int)level;
        if ((uint)row >= (uint)Blocks.Length)
        {
            diagnosticMessage = "QR Code 纠错等级必须为 L、M、Q 或 H。";
            return null;
        }

        int capacity = 0;
        for (int i = 0; i < TotalCodewords.Length; i++)
        {
            QrSymbol symbol = new(i + 1, Blocks[row][i], CorrectionLengths[row][i]);
            // 模式和计数占 12 或 20 位。ECI 与它们合并后恰好按字节对齐，最多只多占一字节。
            capacity = symbol.TotalDataCodewords - (symbol.Version < 10 ? 2 : 3) - (useEci ? 1 : 0);
            if (byteCount <= capacity)
            {
                diagnosticMessage = null;
                return symbol;
            }
        }

        diagnosticMessage = $"QR Code 在 {level} 纠错等级下最多支持 Version 40 的 {capacity} 字节内容。";
        return null;
    }

    /// <summary>从末端向前计算校正图案的中心坐标，行和列共用。</summary>
    /// <returns>递增的模块索引，版本 1 没有校正图案。</returns>
    internal int[] GetAlignmentCenters()
    {
        if (Version == 1) return [];
        int count = (Version / 7) + 2;
        int[] centers = new int[count];
        centers[0] = 6;
        // 除标准单独规定的版本 32，间距取平均间距向上取整后的偶数。
        int step = Version == 32 ? 26 : 2 * (int)Math.Ceiling((MatrixSize - 13) / (2d * (count - 1)));
        for (int i = 1; i < count; i++) centers[i] = MatrixSize - 7 - ((count - 1 - i) * step);
        return centers;
    }
}

using ArtsReport.Core;

namespace ArtsReport.Layout.Barcodes;

/// <summary>按行列索引布置一个 QR 符号，功能区与数据区分开记录以防止重复掩码。</summary>
internal sealed class QrMatrix
{
    private readonly int _size;
    private readonly bool[,] _reserved;
    private readonly bool[,] _modules;

    /// <summary>只为当前符号分配矩阵，保留区由定位和格式信息绘制步骤填充。</summary>
    /// <param name="size">单边模块数，不含静区。</param>
    private QrMatrix(int size)
    {
        _size = size;
        _reserved = new bool[size, size];
        _modules = new bool[size, size];
    }

    /// <summary>绘制功能区、格式与码字，按先行后列的顺序返回最终黑白模块。</summary>
    /// <param name="spec">包含版本号和尺寸的符号参数。</param>
    /// <param name="level">需要向扫码端声明的纠错等级。</param>
    /// <param name="codewords">包含纠错码的完整交错字节序列。</param>
    /// <returns>可供布局、快照和各后端直接使用的正方形矩阵。</returns>
    internal static List<bool> Draw(QrSymbol spec, QrErrorCorrectionLevel level, byte[] codewords)
    {
        QrMatrix matrix = new(spec.MatrixSize);
        matrix.DrawPatterns(spec);
        matrix.DrawFormat(level);
        if (spec.Version >= 7) matrix.DrawVersion(spec.Version);
        matrix.PlaceData(codewords);
        List<bool> result = new(matrix._modules.Length);
        foreach (bool dark in matrix._modules) result.Add(dark);
        return result;
    }

    /// <summary>写入不可被数据或掩码覆盖的模块，白色分隔符也要登记占用。</summary>
    /// <param name="row">从上到下的行号。</param>
    /// <param name="column">从左到右的列号。</param>
    /// <param name="dark">深色为真，浅色为假。</param>
    private void SetFunction(int row, int column, bool dark)
    {
        _reserved[row, column] = true;
        _modules[row, column] = dark;
    }

    /// <summary>三个角先放寻像与分隔符，再绘制校正和时序图案。</summary>
    /// <param name="spec">当前版本的校正图案中心由规格计算。</param>
    private void DrawPatterns(QrSymbol spec)
    {
        DrawTarget(3, 3, true);
        DrawTarget(3, _size - 4, true);
        DrawTarget(_size - 4, 3, true);

        // 版本 7 起，中间校正图案会穿过第 6 行或第 6 列的时序线，只有三个寻像角应当跳过。
        int[] centers = spec.GetAlignmentCenters();
        foreach (int row in centers)
        {
            foreach (int column in centers)
            {
                if (!_reserved[row, column]) DrawTarget(row, column, false);
            }
        }

        for (int index = 8; index < _size - 8; index++)
        {
            if (!_reserved[6, index]) SetFunction(6, index, index % 2 == 0);
            if (!_reserved[index, 6]) SetFunction(index, 6, index % 2 == 0);
        }
    }

    /// <summary>按距中心的方形环带绘制带白边的寻像图案或 5×5 校正图案。</summary>
    /// <param name="centerRow">目标中心行。</param>
    /// <param name="centerColumn">目标中心列。</param>
    /// <param name="finder">为真时绘制角部寻像图案，忽略超出符号的外侧白边。</param>
    private void DrawTarget(int centerRow, int centerColumn, bool finder)
    {
        int radius = finder ? 4 : 2;
        for (int row = Math.Max(0, centerRow - radius); row <= Math.Min(_size - 1, centerRow + radius); row++)
        {
            for (int col = Math.Max(0, centerColumn - radius); col <= Math.Min(_size - 1, centerColumn + radius); col++)
            {
                int ring = Math.Max(Math.Abs(row - centerRow), Math.Abs(col - centerColumn));
                SetFunction(row, col, finder ? ring is 0 or 1 or 3 : ring is 0 or 2);
            }
        }
    }

    /// <summary>写入掩码 0 对应的两份 15 位 BCH 格式信息及固定深色模块。</summary>
    /// <param name="level">已经过符号选择器验证的纠错等级。</param>
    private void DrawFormat(QrErrorCorrectionLevel level)
    {
        int bits = level switch
        {
            QrErrorCorrectionLevel.Low => 0b111011111000100,
            QrErrorCorrectionLevel.Medium => 0b101010000010010,
            QrErrorCorrectionLevel.Quartile => 0b011010101011111,
            QrErrorCorrectionLevel.High => 0b001011010001001,
            _ => throw new ArgumentOutOfRangeException(nameof(level), "未知的 QR 纠错等级。"),
        };

        for (int i = 0; i < 15; i++)
        {
            bool dark = ((bits >> i) & 1) != 0;
            // 主副本由上向下再向左，跳过时序线。另一份由右向左再向下，底部只有七位。
            if (i < 8) SetFunction(i < 6 ? i : i + 1, 8, dark);
            else SetFunction(8, i == 8 ? 7 : 14 - i, dark);

            if (i < 8) SetFunction(8, _size - 1 - i, dark);
            else SetFunction(_size - 15 + i, 8, dark);
        }
        SetFunction(_size - 8, 8, true);
    }

    /// <summary>按版本信息生成多项式补齐 12 位校验，在右上和左下各放置一份。</summary>
    /// <param name="version">版本 7 至 40。</param>
    private void DrawVersion(int version)
    {
        int remainder = version;
        for (int i = 0; i < 12; i++) remainder = (remainder << 1) ^ (((remainder >> 11) & 1) * 0x1F25);
        int bits = (version << 12) | remainder;
        for (int i = 0; i < 18; i++)
        {
            bool dark = ((bits >> i) & 1) != 0;
            int a = _size - 11 + (i % 3);
            int b = i / 3;
            SetFunction(a, b, dark);
            SetFunction(b, a, dark);
        }
    }

    /// <summary>从右下角起逐列对折返写入，跳过保留模块和时序列，余位填零后一起施加掩码 0。</summary>
    /// <param name="codewords">按高位优先顺序读取的交错码字。</param>
    private void PlaceData(byte[] codewords)
    {
        int bit = 0;
        bool upward = true;
        for (int right = _size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right--;
            for (int offset = 0; offset < _size; offset++)
            {
                int row = upward ? _size - 1 - offset : offset;
                for (int col = right; col >= right - 1; col--)
                {
                    if (_reserved[row, col]) continue;
                    bool dark = bit < codewords.Length * 8 && ((codewords[bit / 8] >> (7 - (bit % 8))) & 1) != 0;
                    _modules[row, col] = dark ^ ((row + col) % 2 == 0);
                    bit++;
                }
            }
            upward = !upward;
        }
    }
}

using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Layout.Barcodes;

/// <summary>从 UTF-8 字节段生成 QR Model 2 模块，所有渲染后端共用同一份行优先矩阵。</summary>
internal static class QrEncoder
{
    /// <summary>按指定纠错等级选择最小版本，保留原文空白，超限时不截断业务数据。</summary>
    /// <param name="value">已求值的条码内容。</param>
    /// <param name="level">模板指定的纠错级别。</param>
    /// <param name="diagnosticMessage">超出容量或配置错误时返回中文诊断。</param>
    /// <returns>深色模块为真，编码失败时返回空集合。</returns>
    internal static List<bool> Encode(string value, QrErrorCorrectionLevel level, out string? diagnosticMessage)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        bool useEci = byteCount != value.Length;
        if (QrSymbol.Select(byteCount, useEci, level, out diagnosticMessage) is not { } spec) return [];

        byte[] data = CreateData(Encoding.UTF8.GetBytes(value), spec, useEci);
        byte[] codewords = InterleaveBlocks(data, spec);
        return QrMatrix.Draw(spec, level, codewords);
    }

    /// <summary>将编码标识、长度和正文写成数据码字，未用空间按标准补终止位和交替填充字节。</summary>
    /// <param name="payload">通过容量检查的 UTF-8 数据。</param>
    /// <param name="spec">二维码大小与纠错参数。</param>
    /// <param name="useEci">含非 ASCII 文本时写入 ECI 26，避免扫描器按本地代码页猜测。</param>
    /// <returns>尚未交错的数据码字。</returns>
    private static byte[] CreateData(byte[] payload, QrSymbol spec, bool useEci)
    {
        List<bool> bits = new(spec.TotalDataCodewords * 8);
        if (useEci)
        {
            AppendBits(bits, 0b0111, 4);
            AppendBits(bits, 26, 8);
        }
        AppendBits(bits, 0b0100, 4);
        int countBits = spec.Version >= 10 ? 16 : 8;
        AppendBits(bits, payload.Length, countBits);
        foreach (byte value in payload) AppendBits(bits, value, 8);

        int capacity = spec.TotalDataCodewords * 8;
        int terminatorLength = Math.Min(4, capacity - bits.Count);
        AppendBits(bits, 0, terminatorLength);
        while (bits.Count % 8 != 0) bits.Add(false);

        bool useFirstPad = true;
        while (bits.Count < capacity)
        {
            AppendBits(bits, useFirstPad ? 0xEC : 0x11, 8);
            useFirstPad = !useFirstPad;
        }

        return PackBits(bits, spec.TotalDataCodewords);
    }

    /// <summary>按最高有效位在前的顺序写入定长字段。</summary>
    /// <param name="bits">追加写入的位集合。</param>
    /// <param name="value">非负字段值。</param>
    /// <param name="count">写入位数，零表示容量恰好用尽。</param>
    private static void AppendBits(List<bool> bits, int value, int count)
    {
        for (int index = count - 1; index >= 0; index--)
        {
            bits.Add(((value >> index) & 1) == 1);
        }
    }

    /// <summary>把已补齐到整字节的位流按大端位序打包。</summary>
    /// <param name="bits">模式、长度、正文与填充位。</param>
    /// <param name="codewordCount">当前版本的数据容量，单位为码字。</param>
    /// <returns>按原始数据顺序排列的字节。</returns>
    private static byte[] PackBits(IReadOnlyList<bool> bits, int codewordCount)
    {
        byte[] codewords = new byte[codewordCount];

        for (int index = 0; index < bits.Count && index < codewordCount * 8; index++)
        {
            if (bits[index])
            {
                codewords[index / 8] |= (byte)(1 << (7 - (index % 8)));
            }
        }

        return codewords;
    }

    /// <summary>先分短块再分长块，逐块生成纠错数据，按列输出正文和纠错码字。</summary>
    /// <param name="allData">完整的数据码字。</param>
    /// <param name="spec">当前规格的块数及每块纠错码字数。</param>
    /// <returns>可直接置入矩阵的交错码字序列。</returns>
    private static byte[] InterleaveBlocks(byte[] allData, QrSymbol spec)
    {
        int shortLength = Math.DivRem(allData.Length, spec.BlockCount, out int longBlocks);
        int shortBlocks = spec.BlockCount - longBlocks;
        BarcodeReedSolomon correction = new(spec.EcCodewordsPerBlock, 0x11D, 1);
        byte[][] dataBlocks = new byte[spec.BlockCount][];
        byte[][] ecBlocks = new byte[spec.BlockCount][];
        int offset = 0;
        for (int i = 0; i < spec.BlockCount; i++)
        {
            int length = i < shortBlocks ? shortLength : shortLength + 1;
            dataBlocks[i] = allData[offset..(offset + length)];
            offset += length;
            ecBlocks[i] = correction.Remainder(dataBlocks[i]);
        }

        List<byte> output = new(allData.Length + (spec.BlockCount * spec.EcCodewordsPerBlock));
        int maxDataLen = dataBlocks[^1].Length;
        for (int col = 0; col < maxDataLen; col++)
        {
            foreach (byte[] block in dataBlocks)
            {
                if (col < block.Length) output.Add(block[col]);
            }
        }

        for (int col = 0; col < spec.EcCodewordsPerBlock; col++)
        {
            foreach (byte[] ec in ecBlocks)
            {
                output.Add(ec[col]);
            }
        }

        return output.ToArray();
    }
}

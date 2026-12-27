using System.Buffers.Binary;
using System.IO.Compression;

namespace ArtsReport.Serialization;

/// <summary>模板字符串与FPX共用的有界Gzip正文解码，不解析XML/模型或执行脚本。</summary>
internal static class BoundedGzipPayload
{
    private static readonly uint[] CrcTable = CreateCrcTable();

    /// <summary>解压已受限的输入，并核对最终CRC/ISIZE；返回从零开始的自有流，失败释放缓冲。</summary>
    internal static async Task<MemoryStream> DecompressAsync(byte[] bytes, int length, int maximumBytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        MemoryStream output = new();
        try
        {
            if (length < 18 || length > bytes.Length || length > maximumBytes || bytes[0] != 0x1f || bytes[1] != 0x8b || bytes[2] != 8 || (bytes[3] & 0xe0) != 0)
                throw new InvalidDataException("Gzip头部或尾部不完整，或者压缩输入超过字节上限。");
            using MemoryStream source = new(bytes, 0, length, false);
            using GZipStream gzip = new(source, CompressionMode.Decompress, true);
            byte[] buffer = new byte[81920]; uint crc = uint.MaxValue; int read;
            while ((read = await gzip.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maximumBytes - output.Length + 1)), token).ConfigureAwait(false)) != 0)
            {
                token.ThrowIfCancellationRequested();
                if (output.Length + read > maximumBytes) throw new InvalidDataException("Gzip解压正文超过字节上限。");
                for (int index = 0; index < read; index++) crc = CrcTable[(crc ^ buffer[index]) & 255] ^ (crc >> 8);
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }
            // 某些截断输入被BCL视作EOF；不能只因解出的XML恰好完整就接受缺失/伪造尾部。
            // 核对正文与最终尾部的一致性；不是任意多成员Gzip或独立Deflate边界解析器。
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(length - 8, 4)) != ~crc ||
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(length - 4, 4)) != output.Length)
                throw new InvalidDataException("Gzip校验或原始长度与解压正文不一致。");
            token.ThrowIfCancellationRequested(); output.Position = 0; return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static uint[] CreateCrcTable()
    {
        uint[] table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint value = index;
            for (int bit = 0; bit < 8; bit++) value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xEDB88320u;
            table[index] = value;
        }
        return table;
    }
}

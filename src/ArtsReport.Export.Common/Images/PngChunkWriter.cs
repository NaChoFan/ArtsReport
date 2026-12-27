using System.Buffers.Binary;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>条码和纸面 PNG 共用数据块长度、内容与校验值的写入规则。</summary>
internal static class PngChunkWriter
{
    /// <summary>在产品编码器生成的 PNG 头部后插入物理密度块，保留原压缩像素。</summary>
    /// <param name="png">本次 Skia 编码结果，不接收外部图片。</param>
    /// <param name="dpi">横纵方向相同的每英寸像素数。</param>
    /// <returns>含 pHYs 块和有效校验值的完整 PNG。</returns>
    internal static byte[] WithResolution(ReadOnlySpan<byte> png, int dpi)
    {
        const int headerEnd = 8 + 12 + 13; // 签名及固定长度的 IHDR 数据块。
        if (png.Length < headerEnd || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
            throw new ReportRenderingException("PNG 编码结果缺少完整的图像头。");

        Span<byte> density = stackalloc byte[9];
        double perMeter = Math.Round(LayoutUnitConverter.MillimetersToPixels(1000, dpi));
        if (perMeter > uint.MaxValue) throw new ReportRenderingException("PNG 物理密度超过文件格式上限。");
        BinaryPrimitives.WriteUInt32BigEndian(density, (uint)perMeter);
        BinaryPrimitives.WriteUInt32BigEndian(density[4..], (uint)perMeter);
        density[8] = 1; // PNG 只支持用米表示绝对密度。
        var bytes = new byte[checked(png.Length + 12 + density.Length)];
        using var output = new MemoryStream(bytes);
        output.Write(png[..headerEnd]);
        Write(output, "pHYs", density);
        output.Write(png[headerEnd..]);
        return bytes;
    }

    /// <summary>按 PNG 规范写入单个完整数据块，校验覆盖类型和数据，不包含长度。</summary>
    /// <param name="output">由调用方管理生命周期的输出流。</param>
    /// <param name="type">四字节 ASCII 数据块标识。</param>
    /// <param name="data">待写入的数据，不含长度、类型及校验值。</param>
    internal static void Write(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        Span<byte> typeBytes = stackalloc byte[4];
        System.Text.Encoding.ASCII.GetBytes(type, typeBytes);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = UpdateCrc(0xffffffffu, typeBytes);
        crc = UpdateCrc(crc, data) ^ 0xffffffffu;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    /// <summary>累计单段 PNG 数据的 CRC，允许类型与正文分段输入。</summary>
    /// <param name="crc">前一段的未取反校验值，首段以全一初始化。</param>
    /// <param name="data">本段字节。</param>
    /// <returns>本段累计结果，最后一段结束后由调用方取反。</returns>
    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : 0xedb88320u ^ (crc >> 1);
        }
        return crc;
    }
}

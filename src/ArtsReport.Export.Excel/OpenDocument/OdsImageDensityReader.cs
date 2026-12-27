using System.Buffers.Binary;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>只读取已通过完整像素验证的原始编码中的显式物理密度；未知/冲突信息返回null，不猜设备DPI。</summary>
internal static class OdsImageDensityReader
{
    /// <summary>解析PNG pHYs、JPEG JFIF或BMP DIB，Exif/缺省密度不冒充可靠的原图物理尺寸。</summary>
    /// <param name="bytes">共享验证器已经检查的有界静态编码，不修改字节。</param>
    /// <param name="mime">实际编码媒体类型。</param>
    /// <param name="width">实际解码像素宽度。</param>
    /// <param name="height">实际解码像素高度。</param>
    /// <returns>明确的毫米尺寸；没有绝对单位或存在未处理元数据时为null。</returns>
    internal static OdsImagePhysicalSize? Read(ReadOnlySpan<byte> bytes, string mime, int width, int height) => mime switch
    {
        "image/png" => Png(bytes, width, height),
        "image/jpeg" => Jpeg(bytes, width, height),
        "image/bmp" => Bmp(bytes, width, height),
        _ => null,
    };

    /// <summary>PNG的pHYs只能出现一次且位于IDAT前；校验该块CRC，Exif存在时保留未知状态。</summary>
    private static OdsImagePhysicalSize? Png(ReadOnlySpan<byte> bytes, int width, int height)
    {
        OdsImagePhysicalSize? size = null; bool seenDensity = false, seenPixels = false; int position = 8;
        while (position <= bytes.Length - 12)
        {
            uint rawLength = BinaryPrimitives.ReadUInt32BigEndian(bytes[position..]);
            if (rawLength > (uint)(bytes.Length - position - 12)) return null;
            int length = (int)rawLength; ReadOnlySpan<byte> type = bytes.Slice(position + 4, 4);
            if (type.SequenceEqual("eXIf"u8)) return null;
            if (type.SequenceEqual("IDAT"u8)) seenPixels = true;
            if (type.SequenceEqual("pHYs"u8))
            {
                if (seenDensity || seenPixels || length != 9 || !ValidCrc(bytes.Slice(position + 4, length + 4), BinaryPrimitives.ReadUInt32BigEndian(bytes[(position + length + 8)..]))) return null;
                seenDensity = true; ReadOnlySpan<byte> values = bytes.Slice(position + 8, length);
                if (values[8] != 1) return null;
                size = FromDensity(width, height, BinaryPrimitives.ReadUInt32BigEndian(values), BinaryPrimitives.ReadUInt32BigEndian(values[4..]), 1000);
            }
            position += length + 12;
            if (type.SequenceEqual("IEND"u8)) return position == bytes.Length ? size : null;
        }
        return null;
    }

    /// <summary>扫描首个像素扫描前的JPEG标记；只接受唯一JFIF及明确的英寸/厘米单位，APP1不猜优先级。</summary>
    private static OdsImagePhysicalSize? Jpeg(ReadOnlySpan<byte> bytes, int width, int height)
    {
        int position = 2; bool seenDensity = false; OdsImagePhysicalSize? size = null;
        while (position < bytes.Length)
        {
            if (bytes[position++] != 255) return null;
            while (position < bytes.Length && bytes[position] == 255) position++;
            if (position >= bytes.Length) return null;
            byte marker = bytes[position++];
            if (marker == 0xDA) return size;
            if (marker == 0xD9 || marker == 0 || position > bytes.Length - 2) return null;
            int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[position..]);
            if (length < 2 || length > bytes.Length - position) return null;
            ReadOnlySpan<byte> values = bytes.Slice(position + 2, length - 2);
            if (marker == 0xE1) return null;
            if (marker == 0xE0 && values.StartsWith("JFIF\0"u8))
            {
                if (seenDensity || values.Length < 14 || values[5] != 1 || values[6] > 2 || values.Length != 14 + 3 * values[12] * values[13]) return null;
                seenDensity = true;
                double millimeters = values[7] switch { 1 => 25.4, 2 => 10, _ => 0 };
                size = FromDensity(width, height, BinaryPrimitives.ReadUInt16BigEndian(values[8..]), BinaryPrimitives.ReadUInt16BigEndian(values[10..]), millimeters);
            }
            position += length;
        }
        return null;
    }

    /// <summary>经典Windows DIB/V4/V5头使用每米像素；旧OS/2头或零/负密度保持未知。</summary>
    private static OdsImagePhysicalSize? Bmp(ReadOnlySpan<byte> bytes, int width, int height)
    {
        if (bytes.Length < 54) return null;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[14..]);
        return length is 40 or 108 or 124 && length <= bytes.Length - 14
            ? FromDensity(width, height, BinaryPrimitives.ReadInt32LittleEndian(bytes[38..]), BinaryPrimitives.ReadInt32LittleEndian(bytes[42..]), 1000) : null;
    }

    /// <summary>逐轴转换绝对单位，拒绝非正密度，防止零除或把像素比例当作物理长度。</summary>
    private static OdsImagePhysicalSize? FromDensity(int width, int height, double xDensity, double yDensity, double unitMm) =>
        xDensity > 0 && yDensity > 0 && unitMm > 0 ? new(width * unitMm / xDensity, height * unitMm / yDensity) : null;

    /// <summary>验证pHYs原始类型及数据的CRC32；不需要重新编码或改变原始PNG块。</summary>
    private static bool ValidCrc(ReadOnlySpan<byte> values, uint expected)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in values)
        {
            crc ^= value; for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc == expected;
    }
}

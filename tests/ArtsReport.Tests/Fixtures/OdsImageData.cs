using System.Buffers.Binary;
using SkiaSharp;

namespace ArtsReport.Tests.Fixtures;

/// <summary>生成有明确物理分辨率的合成位图；仅供测试与实际ODS夹具使用，不参与产品导出。</summary>
internal static class OdsImageData
{
    /// <summary>在编码的静态PNG中插入带CRC的pHYs，变体用于无效/冲突元数据拒绝验证。</summary>
    internal static byte[] Png(int width = 40, int height = 20, uint xPpm = 2000, uint yPpm = 2000, string variant = "valid")
    {
        byte[] png = Encode(width, height, false); if (variant == "missing") return png;
        byte[] values = new byte[9]; BinaryPrimitives.WriteUInt32BigEndian(values, xPpm); BinaryPrimitives.WriteUInt32BigEndian(values.AsSpan(4), yPpm);
        values[8] = variant == "unitless" ? (byte)0 : (byte)1;
        byte[] chunk = Chunk("pHYs"u8, values); if (variant == "crc") chunk[^1] ^= 1;
        if (variant == "duplicate") chunk = [..chunk, ..chunk];
        if (variant == "exif") chunk = [..chunk, ..Chunk("eXIf"u8, [73,73,42,0,8,0,0,0,0,0,0,0,0,0])];
        int offset = variant == "late" ? png.Length - 12 : 33;
        return [..png[..offset], ..chunk, ..png[offset..]];
    }

    /// <summary>替换JPEG编码器生成的JFIF密度，单位1是每英寸、2是每厘米，0只表示比例。</summary>
    internal static byte[] Jpeg(byte unit = 1, ushort x = 100, ushort y = 100, bool app1 = false)
    {
        byte[] jpeg = Encode(40, 20, true);
        int index = jpeg.AsSpan().IndexOf("JFIF\0"u8); if (index < 0) throw new InvalidDataException("测试编码器没有JFIF标记。");
        jpeg[index + 7] = unit; BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(index + 8), x); BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(index + 10), y);
        return app1 ? [..jpeg[..2], 255,225,0,18,69,120,105,102,0,0,73,73,42,0,8,0,0,0,0,0, ..jpeg[2..]] : jpeg;
    }

    /// <summary>生成40×20、24位无压缩BMP，DIB头明确保存每米像素数。</summary>
    internal static byte[] Bmp(int xPpm = 2000, int yPpm = 2000)
    {
        byte[] bytes = new byte[54 + 40 * 20 * 3]; bytes[0] = (byte)'B'; bytes[1] = (byte)'M';
        PutInt(bytes, 2, bytes.Length); PutInt(bytes, 10, 54); PutInt(bytes, 14, 40); PutInt(bytes, 18, 40); PutInt(bytes, 22, 20); bytes[26] = 1; bytes[28] = 24;
        PutInt(bytes, 34, bytes.Length - 54); PutInt(bytes, 38, xPpm); PutInt(bytes, 42, yPpm); for (int index = 54; index < bytes.Length; index += 3) bytes[index] = 255;
        return bytes;
    }

    /// <summary>写入本夹具的DIB小端整数。</summary>
    private static void PutInt(byte[] bytes, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);

    /// <summary>为准备布局创建嵌入来源，不依赖文件或网络。</summary>
    internal static string Source(byte[] bytes, string mime = "image/png") => "data:" + mime + ";base64," + Convert.ToBase64String(bytes);

    /// <summary>生成左侧半透明、右侧不透明的PNG，核对全局opacity不破坏每像素alpha。</summary>
    /// <returns>两像素原始编码，供测试和实际文件夹具共用。</returns>
    internal static byte[] AlphaPng() => Encode(2, 1, false, 128);

    /// <summary>生成左右不同颜色的静态原始像素，便于后续独立裁剪比例核对。</summary>
    /// <param name="width">像素宽度。</param>
    /// <param name="height">像素高度。</param>
    /// <param name="jpeg">是否使用JPEG编码。</param>
    /// <param name="leftAlpha">左半部分alpha，默认255保持原夹具。</param>
    /// <returns>合成编码字节。</returns>
    private static byte[] Encode(int width, int height, bool jpeg, byte leftAlpha = 255)
    {
        using SKBitmap bitmap = new(width, height); bitmap.Erase(SKColors.CornflowerBlue);
        for (int y = 0; y < height; y++) for (int x = 0; x < width / 2; x++) bitmap.SetPixel(x, y, SKColors.OrangeRed.WithAlpha(leftAlpha));
        using SKImage image = SKImage.FromBitmap(bitmap); using SKData data = image.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 100); return data.ToArray();
    }

    /// <summary>按PNG规范封装一个独立块，使用CRC32校验类型和数据。</summary>
    private static byte[] Chunk(ReadOnlySpan<byte> type, byte[] values)
    {
        byte[] bytes = new byte[values.Length + 12]; BinaryPrimitives.WriteInt32BigEndian(bytes, values.Length); type.CopyTo(bytes.AsSpan(4)); values.CopyTo(bytes, 8);
        uint crc = uint.MaxValue;
        foreach (byte value in bytes.AsSpan(4, values.Length + 4))
        {
            crc ^= value; for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(bytes.Length - 4), ~crc); return bytes;
    }
}

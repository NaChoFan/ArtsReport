using System.Buffers.Binary;
using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Layout;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>演示文稿支持的内联静态位图，不访问文件系统和网络。</summary>
/// <param name="Data">原始位图字节。</param>
/// <param name="Extension">按真实签名识别的文件后缀。</param>
/// <param name="Width">像素宽度。</param>
/// <param name="Height">像素高度。</param>
internal sealed record SlidePicture(byte[] Data, string Extension, int Width, int Height)
{
    /// <summary>只读取有界的 PNG 与 JPEG。浏览器避免加载原生图片库，其他宿主额外做完整解码校验。</summary>
    /// <param name="source">Base64 或内联数据地址。</param>
    /// <returns>受支持的图片，非法输入返回空。</returns>
    internal static SlidePicture? Decode(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > 12 * 1024 * 1024) return null;
        if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = source.IndexOf(',');
            if (comma < 0 || !source.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
            source = source[(comma + 1)..];
        }
        try
        {
            var bytes = Convert.FromBase64String(source);
            if (bytes.Length is < 24 or > 8 * 1024 * 1024) return null;
            var image = ReadDimensions(bytes);
            if (image is null || image.Width is < 1 or > 8192 || image.Height is < 1 or > 8192
                || (long)image.Width * image.Height > 16_000_000) return null;
            if (!OperatingSystem.IsBrowser()) PictureRasterValidator.Validate(bytes);
            return image;
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException) { return null; }
    }

    /// <summary>从 PNG 头或 JPEG 帧开始段取得尺寸，逐段检查偏移及长度。</summary>
    /// <param name="bytes">已限制长度的字节数组。</param>
    /// <returns>可用于布局的图片。</returns>
    private static SlidePicture? ReadDimensions(byte[] bytes)
    {
        ReadOnlySpan<byte> data = bytes;
        if (data.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) && data[12..16].SequenceEqual("IHDR"u8)
            && data[^8..^4].SequenceEqual("IEND"u8))
            return new(bytes, "png", BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
        if (data[0] != 0xff || data[1] != 0xd8 || data[^2] != 0xff || data[^1] != 0xd9) return null;
        int offset = 2;
        while (offset + 4 <= data.Length && data[offset] == 0xff)
        {
            byte marker = data[offset + 1];
            if (marker == 0xff) { offset++; continue; }
            int length = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 2)..]);
            if (length < 2 || offset + 2 + length > data.Length || marker is 0xda or 0xd9) return null;
            if (marker is 0xc0 or 0xc1 or 0xc2 && length >= 8)
                return new(bytes, "jpg", BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 7)..]),
                    BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 5)..]));
            offset += 2 + length;
        }
        return null;
    }

    /// <summary>等比缩放并按报表的九宫格对齐放在目标区域中。</summary>
    /// <param name="bounds">毫米外框。</param>
    /// <param name="width">原图宽度。</param>
    /// <param name="height">原图高度。</param>
    /// <param name="alignment">对齐位置。</param>
    /// <returns>不超出外框的位图矩形。</returns>
    internal static LayoutRectangle Fit(LayoutRectangle bounds, int width, int height, PictureImageAlign alignment)
    {
        double ratio = Math.Min(bounds.Width / width, bounds.Height / height);
        double w = width * ratio, h = height * ratio;
        int index = Math.Clamp((int)alignment - 1, 0, 8);
        return new(bounds.Left + (bounds.Width - w) * (index % 3) / 2,
            bounds.Top + (bounds.Height - h) * (index / 3) / 2, w, h);
    }
}

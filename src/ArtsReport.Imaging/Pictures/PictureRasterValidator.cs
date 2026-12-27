using SkiaSharp;

namespace ArtsReport.Imaging;

/// <summary>验证嵌入静态位图的实际编码和有界像素解码；不读取路径、获取网址或接受SVG等活动文档。</summary>
public static class PictureRasterValidator
{
    /// <summary>验证PNG/JPEG/静态GIF/BMP完整可解码，返回实际MIME；先检查尺寸再分配像素，动画明确拒绝。</summary>
    /// <param name="bytes">调用方提供的编码字节，最多8MiB。</param>
    /// <returns>实际图片MIME，不信任文件扩展名或Data URL声明。</returns>
    /// <exception cref="InvalidDataException">编码损坏、动画/格式不支持，或超过8192边长/1600万像素。</exception>
    public static string Validate(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Length > 8 * 1024 * 1024) throw new InvalidDataException("嵌入位图为空或超过8MiB。");
        using SKData data = SKData.CreateCopy(bytes);
        using SKCodec? codec = SKCodec.Create(data);
        if (codec is null) throw new InvalidDataException("嵌入位图编码无效。");
        string mime = codec.EncodedFormat switch { SKEncodedImageFormat.Png => "image/png", SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Gif => "image/gif", SKEncodedImageFormat.Bmp => "image/bmp", _ => throw new InvalidDataException("嵌入位图格式尚未支持。") };
        SKImageInfo info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || info.Width > 8192 || info.Height > 8192 || (long)info.Width * info.Height > 16_000_000 || codec.FrameCount > 1)
            throw new InvalidDataException("嵌入位图尺寸/像素数量超过限额或包含动画。");
        // 只识别文件头会放过截断的像素数据；在预算内实际解码，坏图片不能等到导出时静默消失。
        using SKBitmap bitmap = new(info.WithColorType(SKColorType.Bgra8888));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException("嵌入位图像素数据不完整或无效。");
        return mime;
    }
}

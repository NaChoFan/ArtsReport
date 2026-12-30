using SkiaSharp;

namespace ArtsReport.Imaging;

/// <summary>
/// 提供与具体导出格式无关的跨平台图片像素处理。
/// </summary>
public static class PictureImageProcessor
{
    /// <summary>
    /// 将图片中与指定颜色 RGB 完全相同的像素改为透明，并返回 PNG Data URL。
    /// 对于受限路径 SVG，桌面输出先生成静态位图，浏览器直接使用经校验的图形。
    /// 普通位图无透明色、来源不可读取或格式不支持时仍返回原来源。
    /// </summary>
    public static string ApplyTransparentColor(string source, string? transparentColor)
    {
        if (string.IsNullOrEmpty(source)) return string.Empty;
        if (source.StartsWith(EmbeddedSvgImage.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            // 即使来源来自 JSON 或表达式，也不能跳过 FRX 导入时的图元和资源校验。
            try { source = EmbeddedSvgImage.ForOutput(source[EmbeddedSvgImage.Prefix.Length..]); }
            catch (InvalidDataException) { return string.Empty; }
            if (OperatingSystem.IsBrowser()) return source;
        }
        // WebAssembly 没有桌面 Skia 解码器。浏览器宿主在排版后通过 Canvas 固化透明色。
        if (OperatingSystem.IsBrowser() || string.IsNullOrWhiteSpace(source) || !TryParseOpaqueColor(transparentColor, out SKColor keyColor)) return source;
        try
        {
            byte[]? bytes = LoadBytes(source);
            if (bytes is null) return source;
            using SKBitmap? bitmap = SKBitmap.Decode(bytes);
            if (bitmap is null) return source;
            bool changed = false;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    SKColor pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red != keyColor.Red || pixel.Green != keyColor.Green || pixel.Blue != keyColor.Blue) continue;
                    bitmap.SetPixel(x, y, new SKColor(pixel.Red, pixel.Green, pixel.Blue, 0));
                    changed = true;
                }
            }
            if (!changed) return source;
            using SKImage image = SKImage.FromBitmap(bitmap);
            using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
            return $"data:image/png;base64,{Convert.ToBase64String(data.ToArray())}";
        }
        catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException)
        {
            return source;
        }
    }

    /// <summary>仅接受不透明颜色作为色键；透明色表示关闭该功能。</summary>
    private static bool TryParseOpaqueColor(string? value, out SKColor color)
    {
        color = default;
        return !string.IsNullOrWhiteSpace(value) && SKColor.TryParse(value, out color) && color.Alpha > 0;
    }

    /// <summary>加载安全 Data URL 或本地文件内容；网络下载仍由宿主的数据获取层负责。</summary>
    private static byte[]? LoadBytes(string source)
    {
        if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = source.IndexOf(',');
            return comma >= 0 && source[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(source[(comma + 1)..])
                : null;
        }
        return File.Exists(source) ? File.ReadAllBytes(source) : null;
    }
}

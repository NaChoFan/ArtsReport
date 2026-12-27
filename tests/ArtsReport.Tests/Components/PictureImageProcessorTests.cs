using ArtsReport.Imaging;
using SkiaSharp;

namespace ArtsReport.Tests.Components;

/// <summary>
/// 验证跨输出共享的图片像素处理。
/// </summary>
public sealed class PictureImageProcessorTests
{
    /// <summary>验证色键只清除 RGB 完全匹配的像素，并统一转成带 Alpha 的 PNG Data URL。</summary>
    [Fact]
    public void TransparentColorProducesExactAlphaKey()
    {
        using SKBitmap bitmap = new(2, 1);
        bitmap.SetPixel(0, 0, SKColors.Magenta);
        bitmap.SetPixel(1, 0, SKColors.Blue);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        string source = $"data:image/png;base64,{Convert.ToBase64String(encoded.ToArray())}";

        string processed = PictureImageProcessor.ApplyTransparentColor(source, "#ff00ff");

        Assert.StartsWith("data:image/png;base64,", processed, StringComparison.Ordinal);
        using SKBitmap decoded = SKBitmap.Decode(Convert.FromBase64String(processed[(processed.IndexOf(',') + 1)..]));
        Assert.Equal(0, decoded.GetPixel(0, 0).Alpha);
        Assert.Equal(SKColors.Blue, decoded.GetPixel(1, 0));
    }

    /// <summary>验证禁用色键或不可解码来源不会破坏原始值。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("transparent")]
    public void DisabledTransparentColorKeepsSource(string? color)
    {
        const string source = "not-an-image";
        Assert.Equal(source, PictureImageProcessor.ApplyTransparentColor(source, color));
    }
}

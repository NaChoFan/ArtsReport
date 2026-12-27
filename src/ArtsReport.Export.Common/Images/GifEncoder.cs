using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>写单帧 GIF89a，调色板包含 216 种网页色和 40 级等距灰阶，适合文本与条码。</summary>
internal static class GifEncoder
{
    /// <summary>顺序量化不透明像素并进行 GIF LZW 压缩，无中间索引图。</summary>
    /// <param name="paper">连续画布，允许包含页间展示间隔。</param>
    /// <param name="token">逐行检查取消操作。</param>
    /// <returns>包含全局调色板和一个完整图像描述块的 GIF。</returns>
    /// <exception cref="ReportRenderingException">任一边超出 GIF 的 16 位尺寸。</exception>
    internal static byte[] Write(RasterPaper paper, CancellationToken token)
    {
        if (paper.Width > ushort.MaxValue || paper.Height > ushort.MaxValue)
            throw new ReportRenderingException("GIF 单边不能超过 65535 像素，请分批导出。");
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("GIF89a"u8);
        w.Write((ushort)paper.Width); w.Write((ushort)paper.Height);
        w.Write((byte)0xF7); w.Write((byte)255); w.Write((byte)0);
        for (int i = 0; i < 216; i++)
        {
            w.Write((byte)(51 * (i / 36))); w.Write((byte)(51 * (i / 6 % 6))); w.Write((byte)(51 * (i % 6)));
        }
        for (int i = 0; i < 40; i++)
        for (int c = 0; c < 3; c++) w.Write((byte)((i * 255 + 19) / 39));
        w.Write((byte)0x2C); w.Write(0);
        w.Write((ushort)paper.Width); w.Write((ushort)paper.Height);
        w.Write((byte)0); w.Write((byte)8);
        var encoder = new GifCodeStream(w);
        for (int y = 0; y < paper.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            var row = paper.ReadRow(y).Span;
            for (int x = 0; x < paper.Width; x++)
            {
                int rgb = paper.Color(row, x);
                int r = rgb >> 16, g = rgb >> 8 & 255, b = rgb & 255;
                encoder.Add(r == g && g == b ? 216 + (r * 39 + 127) / 255
                    : (r + 25) / 51 * 36 + (g + 25) / 51 * 6 + (b + 25) / 51);
            }
        }
        encoder.Finish();
        w.Write((byte)0x3B);
        return stream.ToArray();
    }
}

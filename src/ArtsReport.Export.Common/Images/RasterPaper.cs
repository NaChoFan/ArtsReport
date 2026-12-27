namespace ArtsReport.Export.Common.Images;

/// <summary>引用已验证的不透明纸面像素，只在画布存活期间按行读取，不缓存外部缓冲区。</summary>
/// <param name="Width">有效纸宽像素，不包含其它页面的宽度。</param>
/// <param name="Height">有效纸高像素，不含页间展示间隔。</param>
/// <param name="ReadRow">按零起始行号读取四通道像素，下一行可以复用内存。</param>
/// <param name="Rgba">浏览器使用 RGBA，本机画布为 BGRA。</param>
internal readonly record struct RasterPaper(int Width, int Height, Func<int, ReadOnlyMemory<byte>> ReadRow, bool Rgba)
{
    /// <summary>按亮度阈值把 RGB 纸面转换成单色绘制信号。</summary>
    /// <param name="rgb">红色在高位的 24 位颜色。</param>
    /// <returns>亮度低于一半时返回真。</returns>
    internal static bool IsDark(int rgb) => 299 * (rgb >> 16) + 587 * (rgb >> 8 & 255) + 114 * (rgb & 255) < 128000;

    /// <summary>按 RGB 顺序提取 24 位色值，忽略已合成纸张底色的 Alpha。</summary>
    /// <param name="row">当前行，四字节一个像素。</param>
    /// <param name="x">当前行零起始横坐标。</param>
    /// <returns>高字节为红色的 0xRRGGBB 颜色。</returns>
    internal int Color(ReadOnlySpan<byte> row, int x)
    {
        int p = x * 4;
        return row[p + (Rgba ? 0 : 2)] << 16 | row[p + 1] << 8 | row[p + (Rgba ? 2 : 0)];
    }
}

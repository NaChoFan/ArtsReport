using System.Buffers.Binary;
using System.Runtime.InteropServices;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Common.Images;

/// <summary>编码已绘制的不透明像素，BMP 和 TIFF 同时接收本机 BGRA 和浏览器 RGBA，不重新排版或二次压缩。</summary>
internal static class RasterImageEncoder
{
    /// <summary>按指定编码生成完整文件，原生平台缺少编码器时明确报告失败。</summary>
    /// <param name="bitmap">连续页面画布，由调用者在返回后释放。</param>
    /// <param name="format">预先选择的位图格式。</param>
    /// <param name="paperSizes">按页交替排列的整数宽高，供多页图像截取有效纸张。</param>
    /// <param name="token">原生编码前后及 BMP 写行期间检查的取消令牌。</param>
    /// <returns>带媒体类型的报表图像。</returns>
    internal static RenderResult Encode(SKBitmap bitmap, RenderFormat format, int[] paperSizes, CancellationToken token) =>
        Encode(bitmap, format, paperSizes, null, token);

    /// <summary>按目标格式编码，纸面 PNG 直接从本机压缩缓冲区复制到最终结果，避免额外保留整份图像。</summary>
    /// <param name="bitmap">由调用方管理的连续画布。</param>
    /// <param name="format">实际目标格式。</param>
    /// <param name="paperSizes">交替排列的纸张宽高像素。</param>
    /// <param name="paper">纸面 PNG 的密度设置，其他格式和预览不设置。</param>
    /// <param name="token">控制编码及逐行写入的取消令牌。</param>
    /// <param name="labels">仅为授权的 ZPL 输出提供逐页编码对象。</param>
    /// <returns>含目标编码和媒体类型的完整结果。</returns>
    internal static RenderResult Encode(SKBitmap bitmap, RenderFormat format, int[] paperSizes, PngPageOptions? paper, CancellationToken token,
        Layout.RfidLayoutContent?[]? labels = null)
    {
        token.ThrowIfCancellationRequested();
        if (UsesRawPixels(format))
        {
            return new(format, MediaType(format), EncodeNativePixels(bitmap, format, paperSizes, token, labels));
        }

        var (codec, mime, quality) = format switch
        {
            RenderFormat.Png => (SKEncodedImageFormat.Png, "image/png", 100),
            RenderFormat.Jpeg => (SKEncodedImageFormat.Jpeg, "image/jpeg", 92),
            RenderFormat.WebP => (SKEncodedImageFormat.Webp, "image/webp", 100),
            _ => throw new ReportRenderingException("未注册的位图编码。"),
        };
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData? data = image.Encode(codec, quality);
        token.ThrowIfCancellationRequested();
        if (data is null || data.Size == 0) throw new ReportRenderingException($"当前图形运行库无法生成 {format} 图像。");
        return new(format, mime, paper is not null && format == RenderFormat.Png
            ? PngChunkWriter.WithResolution(data.AsSpan(), paper.Resolution)
            : data.ToArray());
    }

    /// <summary>需要读取像素以逐页保存的文件格式。</summary>
    /// <param name="format">由宿主选择的输出格式。</param>
    /// <returns>是否去除展示间隔和窄页右侧灰底。</returns>
    internal static bool IsPaperFormat(RenderFormat format) => format is RenderFormat.Tiff or RenderFormat.Ps or
        RenderFormat.Xps or RenderFormat.Xaml or RenderFormat.Zpl or RenderFormat.Ppml or RenderFormat.Dxf or RenderFormat.Hpgl;

    /// <summary>确定本机和浏览器共用的编码范围。</summary>
    /// <param name="format">输出格式。</param>
    /// <returns>是否读取原始行交给托管编码器。</returns>
    internal static bool UsesRawPixels(RenderFormat format) => IsPaperFormat(format) ||
        format is RenderFormat.Bmp or RenderFormat.Gif or RenderFormat.Emf;

    /// <summary>由同一格式表给出本机或浏览器的下载类型。</summary>
    /// <param name="format">已确认使用原始像素的格式。</param>
    /// <returns>文件媒体类型。</returns>
    /// <exception cref="ArgumentOutOfRangeException">未注册的文件类型。</exception>
    internal static string MediaType(RenderFormat format) => format switch
    {
        RenderFormat.Bmp => "image/bmp",
        RenderFormat.Tiff => "image/tiff",
        RenderFormat.Gif => "image/gif",
        RenderFormat.Emf => "image/emf",
        RenderFormat.Ps => "application/postscript",
        RenderFormat.Xps => "application/vnd.ms-xpsdocument",
        RenderFormat.Xaml => "application/xaml+xml",
        RenderFormat.Zpl or RenderFormat.Hpgl => "application/octet-stream",
        RenderFormat.Ppml => "application/vnd.ppml+xml",
        RenderFormat.Dxf => "image/vnd.dxf",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>从本机画布按需复制一行，避免另行分配整张未压缩像素图。</summary>
    /// <param name="bitmap">由调用方持有的不透明 BGRA 画布。</param>
    /// <param name="format">使用逐行编码的 BMP 或 TIFF。</param>
    /// <param name="paperSizes">按页交替排列的整数宽高。</param>
    /// <param name="token">编码期间的取消令牌。</param>
    /// <param name="labels">授权的逐页标签数据。</param>
    /// <returns>完整的位图文件。</returns>
    private static byte[] EncodeNativePixels(SKBitmap bitmap, RenderFormat format, int[] paperSizes, CancellationToken token,
        Layout.RfidLayoutContent?[]? labels)
    {
        // 两代 SkiaSharp 的 GetPixelSpan 返回类型不同。指针只在持有位图的同步调用内使用。
        IntPtr pixels = bitmap.GetPixels();
        var rowBytes = new byte[checked(bitmap.Width * 4)];
        var bytes = EncodeRaw(format, (bitmap.Width, bitmap.Height, paperSizes), y =>
        {
            Marshal.Copy(IntPtr.Add(pixels, checked(y * bitmap.RowBytes)), rowBytes, 0, rowBytes.Length);
            return rowBytes;
        }, rgba: false, token, labels);
        GC.KeepAlive(bitmap);
        return bytes;
    }

    /// <summary>将连续像素源交给文件编码器。TIFF 按纸张裁取各页，去掉页间距和窄页右边的灰底。</summary>
    /// <param name="format">使用原始像素的文件格式。</param>
    /// <param name="size">经过预算检查的画布与逐页宽高。</param>
    /// <param name="readRow">按零起始行号同步读取整行，行内存只保证在下一次调用前有效。</param>
    /// <param name="rgba">浏览器为 RGBA，本机为 BGRA。</param>
    /// <param name="token">编码期间的取消令牌。</param>
    /// <param name="labels">宿主授权的逐页标签数据，其他格式始终忽略。</param>
    /// <returns>可独立解码的文件字节。空报表以 1×1 像素表示。</returns>
    internal static byte[] EncodeRaw(RenderFormat format, (int Width, int Height, int[] PaperSizes) size,
        Func<int, ReadOnlyMemory<byte>> readRow, bool rgba, CancellationToken token, Layout.RfidLayoutContent?[]? labels = null)
    {
        token.ThrowIfCancellationRequested();
        if (format == RenderFormat.Bmp) return WriteBitmap((size.Width, size.Height), readRow, rgba, token);
        if (format == RenderFormat.Emf) return EnhancedMetafile.Write(WriteBitmap((size.Width, size.Height), readRow, rgba, token), token);
        if (format == RenderFormat.Gif) return GifEncoder.Write(new(size.Width, size.Height, readRow, rgba), token);
        var pages = new List<RasterPaper>();
        int offset = 0;
        for (int i = 0; i < size.PaperSizes.Length; i += 2)
        {
            token.ThrowIfCancellationRequested();
            int width = size.PaperSizes[i], height = size.PaperSizes[i + 1], top = offset;
            pages.Add(new(width, height, y => readRow(top + y)[..(width * 4)], rgba));
            offset = checked(offset + height + PngReportExporter.DisplayGap);
        }
        if (pages.Count == 0) pages.Add(new(1, 1, _ => new byte[] { 255, 255, 255, 255 }, rgba));
        return format switch
        {
            RenderFormat.Tiff => TiffImageEncoder.Encode(pages.Select(p => (p.Width, p.Height, p.ReadRow)).ToArray(), rgba, token),
            RenderFormat.Xps => FixedPagePackage.Xps(pages, token),
            RenderFormat.Ppml => FixedPagePackage.Ppml(pages, token),
            RenderFormat.Ps or RenderFormat.Zpl => PrintStreamWriter.Write(pages, format == RenderFormat.Zpl, token, labels),
            RenderFormat.Xaml or RenderFormat.Dxf or RenderFormat.Hpgl => PlotDocument.Write(format, pages, token),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }

    /// <summary>由首行在上的不透明像素源生成 BMP，共用行序、文件头和字节对齐规则。</summary>
    /// <param name="size">经统一像素预算校验的画布尺寸。</param>
    /// <param name="readRow">按零起始行号提供一行四通道像素，下一次调用可复用缓冲区。</param>
    /// <param name="rgba">浏览器按 RGBA 返回，本机画布采用 BGRA 顺序。</param>
    /// <param name="token">每行编码前检查的取消令牌。</param>
    /// <returns>含完整文件头及零填充的 24 位位图。</returns>
    private static byte[] WriteBitmap((int Width, int Height) size, Func<int, ReadOnlyMemory<byte>> readRow,
        bool rgba, CancellationToken token)
    {
        const int header = 54;
        int stride = checked((3 * size.Width + 3) & ~3);
        int pixelBytes = checked(stride * size.Height);
        var bytes = new byte[checked(header + pixelBytes)];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10), header);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), size.Height);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(34), pixelBytes);
        // 96 DPI 对应每米约 3780 像素，纵横密度一致。
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(38), 3780);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(42), 3780);
        int blue = rgba ? 2 : 0;
        int red = rgba ? 0 : 2;
        for (int y = 0; y < size.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            var row = readRow(y).Span;
            var dest = bytes.AsSpan(header + (size.Height - 1 - y) * stride, stride);
            for (int x = 0; x < size.Width; x++)
            {
                dest[x * 3] = row[x * 4 + blue];
                dest[x * 3 + 1] = row[x * 4 + 1];
                dest[x * 3 + 2] = row[x * 4 + red];
            }
        }
        return bytes;
    }
}

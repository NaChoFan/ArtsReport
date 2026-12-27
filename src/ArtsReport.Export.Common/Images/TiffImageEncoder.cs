using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>把已绘制的各张不透明纸面直接写成小端、多页、无压缩的标准 TIFF，每页独立保存尺寸与 96 DPI。</summary>
internal static class TiffImageEncoder
{
    private const int HeaderBytes = 8;
    private const ushort TagCount = 16;
    private const int DirectoryBytes = 2 + TagCount * 12 + 4;
    private const int BitsPerSampleBytes = 3 * 2;
    private const int RationalBytes = 8;
    private const int PageHeaderBytes = DirectoryBytes + BitsPerSampleBytes + 2 * RationalBytes;

    /// <summary>先核对所有页面及累计像素预算，再按物理页序逐行写入同一文件缓冲区。输入已合成纸张底色，无需另存透明度。</summary>
    /// <param name="pages">各页正整数像素尺寸及取行委托。行号自上而下从零开始，每像素四字节，下一次读取允许复用缓冲区。</param>
    /// <param name="rgba">浏览器 RGBA 输入为真，本机 BGRA 输入为假。</param>
    /// <param name="token">检查页面、读取行及编码期间均可取消，不返回部分文件。</param>
    /// <returns>包含独立图像目录、条带和页码的完整 TIFF 字节。</returns>
    /// <exception cref="ArgumentNullException">页面集合为空引用。</exception>
    /// <exception cref="ReportRenderingException">缺少页面或取行委托、尺寸或预算无效、输入行过短。</exception>
    /// <exception cref="OperationCanceledException">调用方取消编码。</exception>
    internal static byte[] Encode(IReadOnlyList<(int Width, int Height, Func<int, ReadOnlyMemory<byte>> ReadRow)> pages,
        bool rgba, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(pages);
        token.ThrowIfCancellationRequested();
        // PageNumber 的总页数字段是无符号短整数，不能截断后产生错误目录。
        if (pages.Count is < 1 or > ushort.MaxValue)
            throw new ReportRenderingException("TIFF 需要 1 至 65535 个物理页面。");

        // 只冻结页面描述，不缓存行。取行回调即使复用了上游描述列表，也不能改变已核算的文件边界。
        var input = pages.ToArray();
        long pixels = 0;
        int length = HeaderBytes;
        foreach (var page in input)
        {
            token.ThrowIfCancellationRequested();
            if (page.Width <= 0 || page.Height <= 0 || page.ReadRow is null)
                throw new ReportRenderingException("TIFF 页面尺寸必须为正数，且必须提供像素行读取器。");
            pixels += (long)page.Width * page.Height;
            if (pixels > PngReportExporter.PixelLimit)
                throw new ReportRenderingException("TIFF 页面总像素超过位图导出上限。");
            length = checked(length + PageHeaderBytes + AlignedLength(page.Width * page.Height * 3));
        }

        var file = new byte[length];
        using var stream = new MemoryStream(file, writable: true);
        using var writer = new BinaryWriter(stream);
        writer.Write("II"u8);
        writer.Write((ushort)42);
        writer.Write(HeaderBytes);
        for (int index = 0; index < input.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var page = input[index];
            int bytes = page.Width * page.Height * 3;
            WriteDirectory(writer, (page.Width, page.Height), (index, input.Length), bytes);
            WriteRows(file.AsSpan((int)stream.Position, bytes), page, rgba, token);
            stream.Position += AlignedLength(bytes);
        }

        token.ThrowIfCancellationRequested();
        return file;
    }

    /// <summary>计算单页条带及必要的尾部零字节，确保下一目录从偶数偏移开始，行间不填充。</summary>
    /// <param name="bytes">已通过累计像素预算检查的实际 RGB 字节数。</param>
    /// <returns>按两个字节对齐的条带占用。</returns>
    private static int AlignedLength(int bytes) => bytes + (bytes & 1);

    /// <summary>按标签号递增写单页图像目录。偏移从整个文件起点计算，目录后依次放位深数组、两组分辨率和 RGB 条带。</summary>
    /// <param name="writer">定位在本页起点的小端写入器，返回时位于像素条带起点。</param>
    /// <param name="size">本页像素尺寸，按行存放顶部在先。</param>
    /// <param name="page">本页零起始序号和文档总页数。</param>
    /// <param name="bytes">当前页实际像素字节数，不含页末对齐。</param>
    private static void WriteDirectory(BinaryWriter writer, (int Width, int Height) size, (int Index, int Count) page, int bytes)
    {
        const ushort shortType = 3, longType = 4, rationalType = 5;
        int bits = (int)writer.BaseStream.Position + DirectoryBytes;
        int resolution = bits + BitsPerSampleBytes;
        int strip = resolution + 2 * RationalBytes;

        writer.Write(TagCount);
        WriteTag(writer, 254, longType, page.Count > 1 ? 2 : 0); // 多页文档的单页图像。
        WriteTag(writer, 256, longType, size.Width);
        WriteTag(writer, 257, longType, size.Height);
        WriteTag(writer, 258, shortType, bits, 3);
        WriteTag(writer, 259, shortType, 1); // 无压缩。
        WriteTag(writer, 262, shortType, 2); // RGB。
        WriteTag(writer, 273, longType, strip);
        WriteTag(writer, 274, shortType, 1); // 左上角为原点。
        WriteTag(writer, 277, shortType, 3);
        WriteTag(writer, 278, longType, size.Height);
        WriteTag(writer, 279, longType, bytes);
        WriteTag(writer, 282, rationalType, resolution);
        WriteTag(writer, 283, rationalType, resolution + RationalBytes);
        WriteTag(writer, 284, shortType, 1); // 逐像素交错存放三个通道。
        WriteTag(writer, 296, shortType, 2); // 分辨率以英寸为单位。
        WriteTag(writer, 297, shortType, page.Index | (page.Count << 16), 2);
        writer.Write(page.Index + 1 == page.Count ? 0 : strip + AlignedLength(bytes));
        for (int channel = 0; channel < 3; channel++) writer.Write((ushort)8);
        for (int axis = 0; axis < 2; axis++)
        {
            writer.Write(96);
            writer.Write(1);
        }
    }

    /// <summary>按固定十二字节目录项写入标签。四字节以内的值直接写入，较长数据由调用方预先计算位置。</summary>
    /// <param name="writer">顺序写入当前目录的小端写入器。</param>
    /// <param name="tag">TIFF 标签编号。</param>
    /// <param name="type">标签值的数据类型编号。</param>
    /// <param name="value">内联值的四字节表示，或外部值相对文件起点的偏移。</param>
    /// <param name="count">数据元素数量，按类型的单位计数。</param>
    private static void WriteTag(BinaryWriter writer, ushort tag, ushort type, int value, int count = 1)
    {
        writer.Write(tag);
        writer.Write(type);
        writer.Write(count);
        writer.Write(value);
    }

    /// <summary>把每一行直接转换到最终文件的 RGB 区域，读取下一行前完成本行消费，忽略源行尾对齐字节。</summary>
    /// <param name="output">当前页面的条带切片，不包含末尾对齐字节。</param>
    /// <param name="page">当前页面尺寸和仅在本次同步读取中有效的行源。</param>
    /// <param name="rgba">为真时第一个输入字节为红色，否则为蓝色。</param>
    /// <param name="token">取行前以及超宽行编码期间检查的取消令牌。</param>
    /// <exception cref="ReportRenderingException">读到的行不足以容纳页面声明的像素。</exception>
    /// <exception cref="OperationCanceledException">调用方取消取行或转换。</exception>
    private static void WriteRows(Span<byte> output, (int Width, int Height, Func<int, ReadOnlyMemory<byte>> ReadRow) page,
        bool rgba, CancellationToken token)
    {
        int red = rgba ? 0 : 2;
        int blue = rgba ? 2 : 0;
        int position = 0;
        for (int y = 0; y < page.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = page.ReadRow(y).Span;
            token.ThrowIfCancellationRequested();
            if (row.Length < page.Width * 4)
                throw new ReportRenderingException($"TIFF 第 {y + 1} 行的可用像素不足。");
            for (int x = 0; x < page.Width; x++)
            {
                if ((x & 0x3fff) == 0) token.ThrowIfCancellationRequested();
                output[position++] = row[x * 4 + red];
                output[position++] = row[x * 4 + 1];
                output[position++] = row[x * 4 + blue];
            }
        }
    }
}

using System.Globalization;
using System.Text;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>将纸面像素写成可由宿主保存的 PostScript 或 ZPL 字节，不连接设备。</summary>
internal static class PrintStreamWriter
{
    /// <summary>PS 十六进制或 PPML 内嵌图像编码后的文件预算，以字节计，与绘制像素上限分别生效。</summary>
    internal const int OutputByteLimit = 256 * 1024 * 1024;

    /// <summary>每页写一个独立标签或独立 DSC 页面，禁用环境相关的数字和换行格式。</summary>
    /// <param name="pages">已去掉展示间距的页面集合。</param>
    /// <param name="zebra">输出 203 DPI 的 Zebra 标签，关闭时生成 PostScript Level 2。</param>
    /// <param name="token">每个条带、每行检查取消。</param>
    /// <param name="labels">与物理页一一对应的授权 RFID 编码对象。</param>
    /// <returns>只有 ASCII 内容的打印指令文件。</returns>
    internal static byte[] Write(IReadOnlyList<RasterPaper> pages, bool zebra, CancellationToken token,
        Layout.RfidLayoutContent?[]? labels = null)
    {
        if (labels != null && (!zebra || labels.Length != pages.Count))
            throw new ReportRenderingException("RFID 标签与 ZPL 文件的物理页未能逐页匹配。");
        using var stream = new MemoryStream(zebra ? 0 : PostScriptCapacity(pages, token));
        using var writer = new StreamWriter(stream, Encoding.ASCII, 8192, leaveOpen: true) { NewLine = "\n" };
        if (!zebra)
        {
            writer.WriteLine("%!PS-Adobe-3.0");
            writer.WriteLine("%%Pages: " + pages.Count.ToString(CultureInfo.InvariantCulture));
            writer.WriteLine("%%LanguageLevel: 2");
            writer.WriteLine("%%EndComments");
        }
        for (int index = 0; index < pages.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (zebra) Label(writer, pages[index], token, labels?[index]);
            else PostScript(writer, pages[index], index + 1, token);
        }
        if (!zebra) writer.WriteLine("%%EOF");
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>先计算 RGB 十六进制和每 60 字节换行的开销。文件头、页设置及尾部按固定上界预留。</summary>
    /// <param name="pages">已通过绘制像素检查的页面。</param>
    /// <param name="token">逐页预检时检查取消。</param>
    /// <returns>一次性预留的文件字节数，避免大缓冲区反复扩容。</returns>
    /// <exception cref="ReportRenderingException">单行超出 PostScript 字符串限制，或总文件超过 256 MiB。</exception>
    private static int PostScriptCapacity(IReadOnlyList<RasterPaper> pages, CancellationToken token)
    {
        long bytes = 256;
        foreach (var paper in pages)
        {
            token.ThrowIfCancellationRequested();
            if (paper.Width > 21845) throw new ReportRenderingException("PostScript 单行 RGB 数据不能超过 65535 字节。");
            long row = paper.Width * 3L;
            bytes += 512 + (row * 2 + (row + 59) / 60) * paper.Height;
            if (bytes > OutputByteLimit) throw new ReportRenderingException("PostScript 预计输出超过 256 MiB，请减少页面或分批导出。");
        }
        return (int)bytes;
    }

    /// <summary>单页图像采用设备 RGB。短十六进制行不受文本换行或串行传输字符集影响。</summary>
    /// <param name="writer">ASCII 文本流，不关闭调用方流。</param>
    /// <param name="paper">96 DPI 纸面。</param>
    /// <param name="page">从 1 开始的页序。</param>
    /// <param name="token">逐行取消。</param>
    private static void PostScript(TextWriter writer, RasterPaper paper, int page, CancellationToken token)
    {
        string size = FormattableString.Invariant($"{paper.Width * 0.75:0.##} {paper.Height * 0.75:0.##}");
        writer.WriteLine(FormattableString.Invariant($"%%Page: {page} {page}"));
        writer.WriteLine($"<< /PageSize [{size}] >> setpagedevice");
        writer.WriteLine("gsave");
        writer.WriteLine($"{size} scale");
        byte[] rgb = new byte[paper.Width * 3];
        writer.WriteLine(FormattableString.Invariant($"/row {rgb.Length} string def"));
        writer.WriteLine(FormattableString.Invariant($"{paper.Width} {paper.Height} 8 [{paper.Width} 0 0 -{paper.Height} 0 {paper.Height}]"));
        writer.WriteLine("{ currentfile row readhexstring pop } false 3 colorimage");
        for (int y = 0; y < paper.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            var row = paper.ReadRow(y).Span;
            for (int x = 0; x < paper.Width; x++)
            {
                int color = paper.Color(row, x);
                rgb[x * 3] = (byte)(color >> 16);
                rgb[x * 3 + 1] = (byte)(color >> 8);
                rgb[x * 3 + 2] = (byte)color;
            }
            for (int start = 0; start < rgb.Length; start += 60)
                writer.WriteLine(Convert.ToHexString(rgb, start, Math.Min(60, rgb.Length - start)));
        }
        writer.WriteLine("grestore");
        writer.WriteLine("showpage");
    }

    /// <summary>按 203 DPI 换算尺寸，黑色为一位，行尾补白。按 ^GF 的 99999 字节上限分条，原始数据不会进入指令。</summary>
    /// <param name="writer">目标标签流。</param>
    /// <param name="paper">96 DPI 不透明纸面图像。</param>
    /// <param name="token">条带与行写入期间的取消令牌。</param>
    /// <param name="label">可选的当前物理页 RFID 内容。</param>
    private static void Label(TextWriter writer, RasterPaper paper, CancellationToken token, Layout.RfidLayoutContent? label)
    {
        int width = Math.Max(1, (int)Math.Round(paper.Width * 203d / 96));
        int height = Math.Max(1, (int)Math.Round(paper.Height * 203d / 96));
        if (width > 32000 || height > 32000) throw new ReportRenderingException("ZPL 标签在 203 DPI 下单边不能超过 32000 点。");
        int stride = (width + 7) / 8;
        int maxRows = 99999 / stride;
        byte[] bits = new byte[stride];
        writer.WriteLine(FormattableString.Invariant($"^XA^PW{width}^LL{height}^LH0,0"));
        ZplRfidWriter.Write(writer, label);
        for (int start = 0; start < height; start += maxRows)
        {
            int rows = Math.Min(maxRows, height - start);
            int count = rows * stride;
            writer.Write(FormattableString.Invariant($"^FO0,{start}^GFA,{count},{count},{stride},"));
            for (int y = start; y < start + rows; y++)
            {
                token.ThrowIfCancellationRequested();
                var row = paper.ReadRow((2 * y + 1) * paper.Height / (2 * height)).Span;
                Array.Clear(bits);
                for (int x = 0; x < width; x++)
                {
                    int color = paper.Color(row, (2 * x + 1) * paper.Width / (2 * width));
                    if (RasterPaper.IsDark(color)) bits[x >> 3] |= (byte)(128 >> (x & 7));
                }
                writer.Write(Convert.ToHexString(bits));
            }
            writer.WriteLine("^FS");
        }
        writer.WriteLine("^XZ");
    }
}

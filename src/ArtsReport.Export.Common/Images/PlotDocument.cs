using System.Globalization;
using System.Text;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>将同色像素合并成实心矩形，分别写出 WPF FixedDocument、AutoCAD 实体或 HP-GL/2 填充指令。</summary>
internal static class PlotDocument
{
    private const int MaximumRectangles = 600_000;

    /// <summary>每个 XAML 页和绘图仪页保留独立坐标，DXF 在模型空间纵向排列各纸张，单位毫米。</summary>
    /// <param name="format">仅允许 XAML、DXF 或 HPGL。</param>
    /// <param name="pages">已去除灰色间距的物理纸张。</param>
    /// <param name="token">每行扫描时检查取消。</param>
    /// <returns>不含脚本、模板字符串或外部引用的输出文件。</returns>
    internal static byte[] Write(RenderFormat format, IReadOnlyList<RasterPaper> pages, CancellationToken token)
    {
        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 8192, true) { NewLine = "\r\n" };
        if (format == RenderFormat.Xaml)
            writer.WriteLine("<FixedDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">");
        if (format == RenderFormat.Dxf)
            writer.WriteLine("0\r\nSECTION\r\n2\r\nHEADER\r\n9\r\n$ACADVER\r\n1\r\nAC1018\r\n9\r\n$INSUNITS\r\n70\r\n4\r\n0\r\nENDSEC\r\n0\r\nSECTION\r\n2\r\nENTITIES");

        int top = 0, count = 0;
        for (int index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            if (format == RenderFormat.Xaml)
                writer.WriteLine(FormattableString.Invariant($"<PageContent><FixedPage Width=\"{page.Width}\" Height=\"{page.Height}\" Background=\"White\">"));
            if (format == RenderFormat.Hpgl) writer.WriteLine("IN;SP1;FT1;");
            foreach (var (x, y, right, bottom, color) in Rectangles(page, format == RenderFormat.Hpgl, MaximumRectangles - count, token))
            {
                count++;
                if (format == RenderFormat.Xaml)
                    writer.WriteLine(FormattableString.Invariant($"<Path Fill=\"#{color:X6}\" Data=\"M{x},{y} H{right} V{bottom} H{x} Z\"/>"));
                else if (format == RenderFormat.Hpgl)
                    writer.WriteLine(FormattableString.Invariant($"PU{Plot(x)},{Plot(page.Height - bottom)};RA{Plot(right)},{Plot(page.Height - y)};"));
                else
                    Solid(writer, (index + 1, color, count), (x, top + y, right, top + bottom));
            }
            if (format == RenderFormat.Xaml) writer.WriteLine("</FixedPage></PageContent>");
            if (format == RenderFormat.Hpgl) writer.WriteLine("PU;SP0;PG;");
            top += page.Height;
        }
        if (format == RenderFormat.Xaml) writer.WriteLine("</FixedDocument>");
        if (format == RenderFormat.Dxf) writer.WriteLine("0\r\nENDSEC\r\n0\r\nEOF");
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>从 96 DPI 左上原点纸面换算至每毫米 40 个绘图单位。</summary>
    /// <param name="pixel">已转换为左下原点的坐标。</param>
    /// <returns>距原点的整数绘图单位。</returns>
    private static int Plot(int pixel) => checked((int)Math.Round(pixel * (25.4 * 40 / 96)));

    /// <summary>DXF 实心四边形的第三、四点按 SOLID 要求使用左下、右下次序，与第一行保持一致。</summary>
    /// <param name="writer">当前 ENTITIES 段。</param>
    /// <param name="item">页号、真彩色和文件内递增句柄。</param>
    /// <param name="box">零起始像素边界，右边和底边不包含在内。</param>
    private static void Solid(TextWriter writer, (int Page, int Color, int Handle) item, (int L, int T, int R, int B) box)
    {
        writer.WriteLine(FormattableString.Invariant($"0\r\nSOLID\r\n5\r\n{item.Handle + 256:X}\r\n100\r\nAcDbEntity\r\n8\r\nPAGE{item.Page}\r\n420\r\n{item.Color}\r\n100\r\nAcDbTrace"));
        for (int i = 0; i < 4; i++)
        {
            double x = (i % 2 == 0 ? box.L : box.R) * (25.4 / 96);
            double y = -(i < 2 ? box.T : box.B) * (25.4 / 96);
            writer.WriteLine(FormattableString.Invariant($"1{i}\r\n{x:0.######}\r\n2{i}\r\n{y:0.######}\r\n3{i}\r\n0"));
        }
    }

    /// <summary>只保留上下两行的色段索引，连续同宽同色部分延长，离开色段后立即输出矩形。</summary>
    /// <param name="paper">单张纸面。</param>
    /// <param name="binary">开启时将所有深色像素合成同一个绘图笔色。</param>
    /// <param name="remaining">扣除前面各页后允许新建的矩形数，存入首个色段之前即检查。</param>
    /// <param name="token">逐行检查取消。</param>
    /// <returns>纸面内非白色区域，按矩形结束行顺序输出。</returns>
    /// <exception cref="ReportRenderingException">新色段超过整份文档剩余额度。</exception>
    internal static IEnumerable<(int Left, int Top, int Right, int Bottom, int Color)> Rectangles(
        RasterPaper paper, bool binary, int remaining, CancellationToken token)
    {
        var active = new Dictionary<(int Left, int Right, int Color), int>();
        var next = new Dictionary<(int Left, int Right, int Color), int>();
        for (int y = 0; y <= paper.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            if (y < paper.Height) remaining = ScanLine(paper, (y, binary, remaining, token), active, next);
            foreach (var (key, start) in active) yield return (key.Left, start, key.Right, y, key.Color);
            active.Clear();
            (active, next) = (next, active);
        }
    }

    /// <summary>扫描一行，将仍然延续的色段从旧索引移至新索引，空白留给纸张底色。</summary>
    /// <param name="page">提供行缓冲区的当前纸张。</param>
    /// <param name="line">当前行、单色阈值、尚可创建的矩形数及取消令牌。</param>
    /// <param name="active">上一行尚未结束的色段。</param>
    /// <param name="next">本行延续及新起的色段。</param>
    /// <returns>扣除本行新增色段后，后续行仍可创建的矩形数。</returns>
    private static int ScanLine(RasterPaper page, (int Y, bool Binary, int Remaining, CancellationToken Token) line,
        Dictionary<(int, int, int), int> active, Dictionary<(int, int, int), int> next)
    {
        var row = page.ReadRow(line.Y).Span;
        int start = 0, previous = 0xffffff;
        for (int x = 0; x <= page.Width; x++)
        {
            if ((x & 0x3fff) == 0) line.Token.ThrowIfCancellationRequested();
            int color = x == page.Width ? 0xffffff : page.Color(row, x);
            if (line.Binary) color = RasterPaper.IsDark(color) ? 0 : 0xffffff;
            if (color == previous) continue;
            if (previous != 0xffffff)
            {
                var key = (start, x, previous);
                // 只在新建色块时扣减。等色块结束再计数会让极宽单行先分配超出上限的字典。
                if (!active.Remove(key, out int y))
                {
                    if (line.Remaining == 0) throw new ReportRenderingException("绘图超过 60 万个色块，请减少页面或使用位图格式。");
                    line.Remaining--;
                    y = line.Y;
                }
                next[key] = y;
            }
            previous = color;
            start = x;
        }
        return line.Remaining;
    }
}

using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>通过同页宽栏对照，检查窄栏保留的实际 PDF 字形、裁剪范围和绘制次数。</summary>
public sealed class PdfTextClippingTests
{
    /// <summary>两行使用同一字体和文字。只改变框宽，PDF 仍须各写出一次完全相同的文字序列。</summary>
    /// <param name="alignment">决定从哪一侧或两侧裁切。</param>
    /// <param name="outer">是否按旧宿主的外框裁剪，内框仍负责对齐。</param>
    /// <param name="subset">是否收集字体子集。</param>
    /// <returns>导出并核对矢量指令和同一绘图入口像素的任务。</returns>
    [Theory]
    [InlineData(TextHorizontalAlignment.Left, true, false)]
    [InlineData(TextHorizontalAlignment.Center, true, true)]
    [InlineData(TextHorizontalAlignment.Right, true, false)]
    [InlineData(TextHorizontalAlignment.Left, false, true)]
    [InlineData(TextHorizontalAlignment.Center, false, false)]
    [InlineData(TextHorizontalAlignment.Right, false, true)]
    public async Task NarrowAndWideBoxesEmitTheSameGlyphsOnce(TextHorizontalAlignment alignment, bool outer, bool subset)
    {
        const string value = "2034-12-30 14:59:08";
        var text = new TextLayoutContent
        {
            Text = value, WordWrap = false, Trimming = TextTrimming.None, ClipToObjectBounds = outer,
            HorizontalAlignment = alignment, VerticalAlignment = TextVerticalAlignment.Center,
            Padding = new() { Left = 2, Right = 1 },
        };
        var narrow = new LayoutComponent { FontFamily = "Arial", FontSize = 10, Bounds = new(50, 5, 14, 10), Content = text };
        var wide = new LayoutComponent { FontFamily = "Arial", FontSize = 10, Bounds = new(50, 20, 70, 10), Content = text };
        ReportLayoutDocument layout = new()
        {
            Pages = [new() { PageNumber = 1, Width = 160, Height = 40, Bands = [new() { Components = [narrow, wide] }] }],
        };
        byte[] pdf = (await new PdfReportExporter().RenderAsync(new()
        {
            LayoutDocument = layout, FormatOptions = new PdfExportOptions { SubsetFonts = subset },
        })).Content;
        var runs = await ReadGlyphsAsync(pdf);
        Assert.Equal(2, runs.Length);
        Assert.NotEmpty(runs[1]);
        Assert.Equal(runs[1], runs[0]);
        Assert.Equal(value, text.Text);

        // 像素使用同一个绘图入口，避免仅放宽裁剪框也能通过字形对照。
        using var bitmap = new SKBitmap(400, 100);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        SkiaPdfWriter.DrawComponent(canvas, narrow, SKPoint.Empty);
        var ink = Enumerable.Range(0, bitmap.Width).Where(x =>
            Enumerable.Range(0, bitmap.Height).Any(y => bitmap.GetPixel(x, y).Red < 160)).ToArray();
        Assert.NotEmpty(ink);
        double left = LayoutUnitConverter.MillimetersToPoints(outer ? 50 : 52);
        double right = LayoutUnitConverter.MillimetersToPoints(outer ? 64 : 63);
        // 左、右对齐时起点仍在内框，允许留白和端部字形侧边距，但不允许墨迹越出实际裁剪框。
        Assert.InRange(ink.Min(), (int)Math.Floor(left), (int)Math.Ceiling(left) + 9);
        Assert.InRange(ink.Max(), (int)Math.Floor(right) - 9, (int)Math.Ceiling(right));
    }

    /// <summary>旧宿主折行后末行位于外框下方，PDF 保留原有字形序列，实际墨迹仍必须止于外框下沿。</summary>
    /// <param name="subset">是否开启字体子集收集。</param>
    /// <returns>核对同页矢量指令及真实绘制范围的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyWrappedTextKeepsClippedLineWithoutPaintingOutsideTheBox(bool subset)
    {
        var text = new TextLayoutContent
        {
            Text = "ABCD:", WordWrap = true, Trimming = TextTrimming.None, ClipToObjectBounds = true,
            UseLegacyFontMetrics = true, MeasuredLines = ["ABC", "D:"], FixedLineHeight = 8,
            VerticalAlignment = TextVerticalAlignment.Top,
        };
        var shortBox = new LayoutComponent { FontFamily = "Arial", FontSize = 10, Bounds = new(8, 5, 40, 5), Content = text };
        var tallBox = new LayoutComponent { FontFamily = "Arial", FontSize = 10, Bounds = new(8, 25, 40, 18), Content = text };
        ReportLayoutDocument layout = new()
        {
            Pages = [new() { PageNumber = 1, Width = 70, Height = 52, Bands = [new() { Components = [shortBox, tallBox] }] }],
        };
        byte[] pdf = (await new PdfReportExporter().RenderAsync(new()
        {
            LayoutDocument = layout, FormatOptions = new PdfExportOptions { SubsetFonts = subset },
        })).Content;
        var runs = await ReadGlyphsAsync(pdf);
        Assert.NotEmpty(runs);
        Assert.Equal(0, runs.Length % 2);
        string visible = string.Concat(runs.Skip(runs.Length / 2));
        Assert.NotEmpty(visible);
        Assert.Equal(visible, string.Concat(runs.Take(runs.Length / 2)));

        using var bitmap = new SKBitmap(200, 100);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        SkiaPdfWriter.DrawComponent(canvas, shortBox, SKPoint.Empty);
        int[] ink = Enumerable.Range(0, bitmap.Height).Where(y =>
            Enumerable.Range(0, bitmap.Width).Any(x => bitmap.GetPixel(x, y).Red < 160)).ToArray();
        Assert.NotEmpty(ink);
        Assert.True(ink.Max() < Math.Ceiling(LayoutUnitConverter.MillimetersToPoints(shortBox.Bounds.Bottom)));
    }

    /// <summary>按 PDF 首张内容流的文字绘制顺序读取各次写入的全部字形，不固定字体编号和字距。</summary>
    /// <param name="pdf">本次测试生成的单页 PDF 字节。</param>
    /// <returns>按每个 BT 与 ET 之间的 Tj 字形串合并的结果。</returns>
    private static async Task<string[]> ReadGlyphsAsync(byte[] pdf)
    {
        string body = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/ToUnicode", body, StringComparison.Ordinal);
        string page = Regex.Match(body, @"/Contents (\d+) 0 R").Groups[1].Value;
        var header = Regex.Match(body, $@"\n{page} 0 obj\s*<<[^>]*?/FlateDecode[^>]*?>>\s*stream\r?\n");
        Assert.True(header.Success);
        using var source = new MemoryStream(pdf) { Position = header.Index + header.Length };
        using var compressed = new ZLibStream(source, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed, Encoding.Latin1);
        string commands = await reader.ReadToEndAsync();
        return Regex.Matches(commands, @"\bBT\b(.*?)\bET\b", RegexOptions.Singleline)
            .Select(run => string.Concat(Regex.Matches(run.Value, @"<([0-9A-Fa-f]+)>\s*Tj").Select(m => m.Groups[1].Value)))
            .ToArray();
    }
}

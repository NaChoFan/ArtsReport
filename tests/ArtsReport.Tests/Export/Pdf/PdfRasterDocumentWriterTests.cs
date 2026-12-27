using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>直接验证浏览器连续画布生成的 PDF 图像流和物理页，不借助本机绘图库。</summary>
public sealed class PdfRasterDocumentWriterTests
{
    /// <summary>首张在完整像素中间起印。即使传入整张有色画布，纸面起点以上的像素和超链接也不能进入 PDF。</summary>
    [Fact]
    public void ContinuationClearsPartialRowsAndLinksAbovePaperStart()
    {
        var (context, pixels) = Sample();
        context.LayoutDocument.Pages[0].ContinuationTop = 3.2;
        byte[] bytes = PdfRasterDocumentWriter.Write(context, pixels);
        string pdf = Encoding.Latin1.GetString(bytes);
        Assert.DoesNotContain("/Subtype /Link", pdf);
        var match = Regex.Match(pdf, @"/Filter /FlateDecode /Length (\d+)\s*>>\nstream\n");
        Assert.True(match.Success);
        int length = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        using var source = new MemoryStream(bytes, match.Index + match.Length, length);
        using var zip = new ZLibStream(source, CompressionMode.Decompress);
        var rgb = new byte[96 * 48 * 3];
        zip.ReadExactly(rgb);
        // 3.2 / 12.7 × 48 略大于 12，故前 13 行必须全部保留白底。
        int first = 13 * 96 * 3;
        Assert.All(rgb.Take(first), value => Assert.Equal(byte.MaxValue, value));
        Assert.Equal((250, 20, 10), ((int)rgb[first], (int)rgb[first + 1], (int)rgb[first + 2]));
    }

    /// <summary>将长宽互换的纸张按像素解压，检查页间灰底、右边空白、颜色通道、透明度及物理尺寸。</summary>
    [Fact]
    public void SplitsSheetsAndPreservesPhysicalSizeAndPixels()
    {
        var (context, pixels) = Sample();
        byte[] bytes = PdfRasterDocumentWriter.Write(context, pixels);
        string pdf = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-", pdf);
        Assert.Contains("/MediaBox [0 0 72 36]", pdf);
        Assert.Contains("/MediaBox [0 0 36 72]", pdf);
        Assert.Contains("/Count 2", pdf);
        Assert.Contains("/Width 96 /Height 48", pdf);
        Assert.Contains("/Width 48 /Height 96", pdf);
        var streams = Regex.Matches(pdf, @"/Filter /FlateDecode /Length (\d+)\s*>>\nstream\n");
        Assert.Equal(2, streams.Count);
        for (int i = 0; i < streams.Count; i++)
        {
            var match = streams[i];
            int length = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            using var source = new MemoryStream(bytes, match.Index + match.Length, length);
            using var zip = new ZLibStream(source, CompressionMode.Decompress);
            var rgb = new byte[96 * 48 * 3];
            zip.ReadExactly(rgb);
            Assert.Equal(-1, zip.ReadByte());
            for (int j = 0; j < rgb.Length; j += 3)
            {
                var expected = i == 0 ? (250, 20, 10) : j == 0 ? (255, 255, 255) : (127, 127, 255);
                Assert.Equal(expected, ((int)rgb[j], (int)rgb[j + 1], (int)rgb[j + 2]));
            }
        }
    }

    /// <summary>验证原始签名对象经筛选后仍能与书签、页码和网址链接共享页面，拒绝危险地址及隐藏项。</summary>
    [Fact]
    public void PreservesFilteredFieldsOutlinesAndLinks()
    {
        var (context, pixels) = Sample();
        var options = new PdfExportOptions();
        context.FormatOptions = options;
        byte[] bytes = PdfRasterDocumentWriter.Write(context, pixels);
        string pdf = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/Type /Outlines", pdf);
        Assert.Contains("/FT /Sig", pdf);
        Assert.Single(Regex.Matches(pdf, "/FT /Sig").Cast<Match>());
        Assert.Contains("/Rect [18 18 36 27]", pdf);
        Assert.Equal(3, Regex.Matches(pdf, "/Subtype /Link").Count);
        Assert.Contains("/Dest [7 0 R /Fit]", pdf);
        Assert.Contains("/Dest [7 0 R /XYZ 9 63 null]", pdf);
        Assert.Contains("/URI <" + Convert.ToHexString("https://example.org/test"u8) + ">", pdf);
        Assert.Matches(@"/Annots \[(?:\s*\d+ 0 R){4}\s*\]", pdf);
        Assert.Empty(options.FormFields);
        options.IncludeOutlines = false;
        context.Purpose = RenderPurpose.Print;
        pdf = Encoding.Latin1.GetString(PdfRasterDocumentWriter.Write(context, pixels));
        Assert.DoesNotContain("/FT /Sig", pdf);
        Assert.DoesNotContain("/Type /Outlines", pdf);
    }

    /// <summary>拒绝空布局、越界画布、不支持的归档选项和拼接数据长度错误，取消在分配页面前生效。</summary>
    [Fact]
    public void RejectsWrongInputAndHonorsCancellation()
    {
        var (context, pixels) = Sample();
        Assert.Throws<OperationCanceledException>(() => PdfRasterDocumentWriter.Write(context, pixels, new CancellationToken(true)));
        Assert.Throws<ReportRenderingException>(() => PdfRasterDocumentWriter.Write(new(), []));
        Assert.Throws<ReportRenderingException>(() => PdfRasterDocumentWriter.Write(context, pixels[..^1]));
        Assert.Throws<ReportRenderingException>(() => PdfRasterDocumentWriter.Write(context, [.. pixels, 0]));
        context.FormatOptions = new PdfExportOptions { PdfA = true };
        Assert.Throws<ReportRenderingException>(() => PdfRasterDocumentWriter.Write(context, pixels));
        context.FormatOptions = null;
        context.LayoutDocument.Pages[0].Width = 100000000;
        Assert.Throws<ReportRenderingException>(() => PdfRasterDocumentWriter.Write(context, pixels));
    }

    /// <summary>构造两张物理纸和连续 RGBA 像素，各页下方有 12 行展示间隔，间隔及右侧使用不同颜色。</summary>
    private static (RenderContext Context, byte[] Pixels) Sample()
    {
        var pixels = new byte[96 * (48 + 12 + 96 + 12) * 4];
        Array.Fill(pixels, (byte)77);
        for (int i = 0; i < 96 * 48; i++)
        {
            int offset = i * 4;
            pixels[offset] = 250;
            pixels[offset + 1] = 20;
            pixels[offset + 2] = 10;
            pixels[offset + 3] = 255;
            offset = ((60 + i / 48) * 96 + i % 48) * 4;
            pixels[offset] = pixels[offset + 1] = 0;
            pixels[offset + 2] = 255;
            pixels[offset + 3] = i == 0 ? (byte)0 : (byte)128;
        }
        return (new RenderContext
        {
            Format = RenderFormat.Pdf,
            LayoutDocument = new()
            {
                Pages =
                [
                    new() { Width = 25.4, Height = 12.7, Bands = [new() { Components =
                    [
                        new() { Bounds = new(3.175, 0, 20, 10), Content = new ContainerLayoutContent { Components =
                        [
                            new() { Bounds = new(3.175, 3.175, 6.35, 3.175), ComponentKind = nameof(DigitalSignatureObject), SourceName = "审批" },
                            new() { Bounds = new(0, 0, 3, 3), ComponentKind = nameof(DigitalSignatureObject), Exportable = false },
                        ] } },
                        new() { Bounds = new(0, 0, 3, 3), HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/test" },
                        new() { Bounds = new(3, 0, 3, 3), HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "javascript:void(0)" },
                        new() { Bounds = new(6, 0, 3, 3), HyperlinkKind = ReportHyperlinkKind.PageNumber, HyperlinkValue = "2" },
                        new() { Bounds = new(9, 0, 3, 3), HyperlinkKind = ReportHyperlinkKind.Bookmark, HyperlinkValue = "Next" },
                    ] }] },
                    new() { Width = 12.7, Height = 25.4, Bands = [new() { Components =
                    [
                        new() { Bounds = new(3.175, 3.175, 3, 3), Bookmark = "Next" },
                    ] }] },
                ],
                Outlines = [new() { PageNumber = 2, Text = "第二页" }],
            },
        }, pixels);
    }
}

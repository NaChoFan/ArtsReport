using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Output;

/// <summary>从真实渲染服务生成文件，逐页检查内容、像素、格式边界和输出过滤。</summary>
public sealed class ExtendedFormatTests
{
    /// <summary>构造一组尺寸互换的小纸张和一张空页。非导出色块若泄漏，会把左上角遮成绿色。</summary>
    /// <param name="format">注册表中的格式枚举。</param>
    /// <param name="text">放在最后一页的测试文本。</param>
    /// <returns>可独立更换用途或格式的准备结果。</returns>
    private static RenderContext Sample(RenderFormat format, string? text = null) => new()
    {
        Format = format,
        LayoutDocument = new()
        {
            Pages =
            [
                new() { PageNumber = 1, Width = 25.4, Height = 12.7, Bands = [new() { Components =
                [
                    new() { Bounds = new(0, 0, 8, 8), Background = "#FF0000" },
                    new() { Bounds = new(0, 0, 8, 8), Background = "#00FF00", Exportable = false,
                        Content = new TextLayoutContent { Text = "EXCLUDED" } },
                ] }] },
                new() { PageNumber = 2, Width = 12.7, Height = 25.4 },
                new() { PageNumber = 3, Width = 25.4, Height = 25.4, Bands = [new() { Components =
                [
                    new() { Bounds = new(0, 0, 8, 8), Background = "#0000FF",
                        Content = text is null ? null : new TextLayoutContent { Text = text } },
                ] }] },
            ],
        },
    };

    /// <summary>检查滤除后表格数据、中文、特殊字符和空页，拒绝把 TeX 字段解释为命令。</summary>
    /// <param name="format">正文型文件格式。</param>
    /// <returns>按约定解码并检验正文的任务。</returns>
    [Theory]
    [InlineData(RenderFormat.Tex)]
    [InlineData(RenderFormat.Dbf)]
    [InlineData(RenderFormat.Mht)]
    [InlineData(RenderFormat.Txt)]
    public async Task TextAndDataFilesRespectValues(RenderFormat format)
    {
        const string text = @"费用\input{test}%&_^#";
        byte[] file = (await ReportRenderServiceFactory.CreateDefault().RenderAsync(Sample(format, text))).Content;
        string content = Encoding.UTF8.GetString(file);
        if (format == RenderFormat.Mht)
        {
            string base64 = content.Split("\r\n\r\n")[2].Split("\r\n------")[0];
            content = System.Net.WebUtility.HtmlDecode(Encoding.UTF8.GetString(Convert.FromBase64String(base64)));
            Assert.Contains("<!doctype html>", content);
        }
        Assert.DoesNotContain("EXCLUDED", content);
        if (format == RenderFormat.Tex)
        {
            Assert.Contains(@"费用\textbackslash{}input\{test\}\%\&\_\textasciicircum{}\#", content);
            Assert.DoesNotContain(@"\input{test}", content);
            Assert.Equal(2, content.Split(@"\newpage").Length - 1);
        }
        else Assert.Contains(text, content);
        if (format == RenderFormat.Txt) Assert.Equal(2, content.Count(c => c == '\f'));
        if (format != RenderFormat.Dbf) return;
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)));
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(8));
        Assert.Equal("3", content.Substring(offset + 1, 10).Trim());
        Assert.Equal(Encoding.UTF8.GetByteCount(text), file[80]);
        Assert.Equal(26, file[^1]);
        await Assert.ThrowsAsync<ReportRenderingException>(() => ExtendedReportFormats.Create(format)
            .RenderAsync(Sample(format, new string('中', 85))));
    }

    /// <summary>核对 GIF 跨页像素、EMF 记录边界和 DIB 行序，两个文件共用相同尺寸。</summary>
    /// <returns>真实图像解码及二进制目录读取的任务。</returns>
    [Fact]
    public async Task IndexedAndMetafilePreservePaperPixels()
    {
        var renderer = ReportRenderServiceFactory.CreateDefault();
        byte[] gif = (await renderer.RenderAsync(Sample(RenderFormat.Gif))).Content;
        using var bitmap = SKBitmap.Decode(gif);
        Assert.NotNull(bitmap);
        Assert.Equal((96, 276), (bitmap.Width, bitmap.Height));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(3, 3));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(3, 171));
        Assert.Equal(SKColors.White, bitmap.GetPixel(3, 73));
        byte[] emf = (await renderer.RenderAsync(Sample(RenderFormat.Emf))).Content;
        int Word(int offset) => BinaryPrimitives.ReadInt32LittleEndian(emf.AsSpan(offset));
        Assert.Equal(0x464D4520, Word(40));
        Assert.Equal(emf.Length, Word(48));
        Assert.Equal(81, Word(108));
        Assert.Equal(14, Word(108 + Word(112)));
        int pixelData = 108 + Word(108 + 56);
        Assert.Equal(new byte[] { 0, 0, 255 }, emf.AsSpan(pixelData + 275 * 288, 3).ToArray());
    }

    /// <summary>逐个回读 XPS 固定页和对应 PPML 资源，TIFF 宽高和首像素必须随纸张而变。</summary>
    /// <returns>内部资源可达性及二进制内容验证任务。</returns>
    [Fact]
    public async Task FixedDocumentsUseOneImagePerPhysicalPage()
    {
        var renderer = ReportRenderServiceFactory.CreateDefault();
        using var archive = new ZipArchive(new MemoryStream((await renderer.RenderAsync(Sample(RenderFormat.Xps))).Content));
        var job = XDocument.Parse(Encoding.UTF8.GetString((await renderer.RenderAsync(Sample(RenderFormat.Ppml))).Content));
        var images = job.Descendants().Where(e => e.Name.LocalName == "INTERNAL_DATA").ToArray();
        Assert.Equal(3, images.Length);
        for (int i = 0; i < images.Length; i++)
        {
            using var page = archive.GetEntry($"Pages/{i + 1}.fpage")!.Open();
            var root = XDocument.Load(page).Root!;
            Assert.Equal(i == 1 ? "48" : "96", root.Attribute("Width")?.Value);
            Assert.Equal(i == 0 ? "48" : "96", root.Attribute("Height")?.Value);
            using var stream = archive.GetEntry($"Images/{i + 1}.tif")!.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            byte[] resource = Convert.FromBase64String(images[i].Value);
            Assert.Equal(resource, copy.ToArray());
            Assert.True(resource.AsSpan().StartsWith("II*\0"u8));
        }
    }

    /// <summary>命令文件必须输出三张纸。ZPL 校验每个分条的行字节数、总字节数和十六进制载荷。</summary>
    /// <returns>打印内容验证，不枚举设备或发起出纸。</returns>
    [Fact]
    public async Task PrintFilesAreSelfContainedAndHaveBoundedStrips()
    {
        var service = ReportRenderServiceFactory.CreateDefault();
        var label = Sample(RenderFormat.Zpl);
        label.LayoutDocument.Pages[0].Width = 210;
        label.LayoutDocument.Pages[0].Height = 297;
        string zpl = Encoding.ASCII.GetString((await service.RenderAsync(label)).Content);
        Assert.Equal(3, zpl.Split("^XZ").Length - 1);
        var strips = zpl.Split("^GFA,").Skip(1).ToArray();
        Assert.True(strips.Length > 3);
        foreach (var strip in strips)
        {
            var fields = strip.Split("^FS")[0].Split(',');
            int length = int.Parse(fields[0]);
            Assert.InRange(length, 1, 99999);
            Assert.Equal(fields[0], fields[1]);
            Assert.Equal(0, length % int.Parse(fields[2]));
            Assert.Equal(length, Convert.FromHexString(fields[3]).Length);
        }
        var ps = Encoding.ASCII.GetString((await service.RenderAsync(Sample(RenderFormat.Ps))).Content);
        Assert.Equal(3, ps.Split("showpage").Length - 1);
        Assert.Contains("/PageSize [72 36]", ps);
        Assert.Contains("colorimage\nFF0000", ps);
        var hp = Encoding.ASCII.GetString((await service.RenderAsync(Sample(RenderFormat.Hpgl))).Content);
        Assert.Equal(3, hp.Split("PG;").Length - 1);
        Assert.Contains("RA", hp);
        var dxf = Encoding.ASCII.GetString((await service.RenderAsync(Sample(RenderFormat.Dxf))).Content);
        Assert.Contains("PAGE3\r\n420\r\n255", dxf);
        Assert.DoesNotContain("420\r\n65280\r\n", dxf);
        var xaml = XDocument.Parse(Encoding.UTF8.GetString((await service.RenderAsync(Sample(RenderFormat.Xaml))).Content));
        Assert.Equal(3, xaml.Root!.Elements().Count());
        Assert.Contains("#FF0000", xaml.ToString());
        Assert.DoesNotContain("#00FF00", xaml.ToString());
    }
}

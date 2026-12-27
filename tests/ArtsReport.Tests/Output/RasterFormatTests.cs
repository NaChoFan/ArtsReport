using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Server;
using SkiaSharp;

namespace ArtsReport.Tests.Output;

/// <summary>真实解码多页图像，验证输出用途、纸张位置、上下方向、编码标记及服务端接线。</summary>
public sealed class RasterFormatTests
{
    /// <summary>嵌套色块在三种用途下显示不同颜色，奇数宽度迫使 BMP 写入额外行尾填充。</summary>
    /// <param name="format">通过产品导出器注册表选择的位图编码。</param>
    /// <param name="mediaType">与字节一致的响应媒体类型。</param>
    /// <returns>实际导出、格式判定及解码断言完成的任务。</returns>
    [Theory]
    [InlineData(RenderFormat.Png, "image/png")]
    [InlineData(RenderFormat.Jpeg, "image/jpeg")]
    [InlineData(RenderFormat.WebP, "image/webp")]
    [InlineData(RenderFormat.Bmp, "image/bmp")]
    public async Task EncodedPixelsMatchPurpose(RenderFormat format, string mediaType)
    {
        var page = new ReportLayoutPage
        {
            Width = 25.5, Height = 25.4, PageNumber = 1,
            Bands = [new() { Components = [new()
            {
                Bounds = new(2, 2, 21, 21),
                Content = new ContainerLayoutContent
                {
                    Components =
                    [
                        new() { Bounds = new(0, 0, 10, 10), Background = "#FF0000", Printable = false },
                        new() { Bounds = new(10, 10, 10, 10), Background = "#0000FF", Exportable = false },
                    ],
                },
            }] }],
        };
        var service = ReportRenderServiceFactory.CreateDefault();
        var context = new RenderContext { Format = format, LayoutDocument = new() { Pages = [page, page] } };
        foreach (var purpose in Enum.GetValues<RenderPurpose>())
        {
            context.Purpose = purpose;
            var result = await service.RenderAsync(context);
            Assert.Equal(mediaType, result.ContentType);
            Assert.Equal(format, result.Format);
            if (format == RenderFormat.Bmp)
            {
                Assert.True(result.Content.AsSpan().StartsWith("BM"u8));
                Assert.Equal(result.Content.Length, BinaryPrimitives.ReadInt32LittleEndian(result.Content.AsSpan(2)));
                Assert.Equal(24, BinaryPrimitives.ReadInt16LittleEndian(result.Content.AsSpan(28)));
            }
            if (format == RenderFormat.Jpeg) Assert.Equal(0xFF, result.Content[0]);
            if (format == RenderFormat.WebP) Assert.True(result.Content.AsSpan(8).StartsWith("WEBP"u8));
            using var bitmap = SKBitmap.Decode(result.Content);
            Assert.NotNull(bitmap);
            Assert.Equal(97, bitmap.Width);
            Assert.Equal(216, bitmap.Height);
            foreach (int offset in new[] { 0, 108 })
            {
                var red = bitmap.GetPixel(24, offset + 24);
                var blue = bitmap.GetPixel(64, offset + 64);
                Assert.True(red.Red > 235 && blue.Blue > 235);
                Assert.Equal(purpose != RenderPurpose.Print, red.Blue < 20);
                Assert.Equal(purpose != RenderPurpose.Export, blue.Red < 20);
            }
        }
        if (format != RenderFormat.Png) return;
        context.FormatOptions = new PngPrintOptions();
        context.Purpose = RenderPurpose.Export;
        using var print = SKBitmap.Decode((await service.RenderAsync(context)).Content);
        Assert.Equal(192, print.Height);
        Assert.Equal(SKColors.White, print.GetPixel(24, 24));
        Assert.Equal(SKColors.Blue, print.GetPixel(64, 64));
    }

    /// <summary>两张不同尺寸的纸必须分别成帧，第二页的首行直接接正文，不包含灰色间隔或右侧空白。</summary>
    /// <returns>经正式注册表渲染并从目录逐页读取像素的验证任务。</returns>
    [Fact]
    public async Task TiffCropsEachPaperAndHonorsVisibility()
    {
        ReportLayoutPage MakePage(double width, double height, string color) => new()
        {
            Width = width, Height = height,
            Bands = [new() { Components =
            [
                new() { Bounds = new(0, 0, width, height), Background = color },
                new() { Bounds = new(0, 0, width, height), Background = "#00FF00", Exportable = false },
            ] }],
        };
        var result = await ReportRenderServiceFactory.CreateDefault().RenderAsync(new()
        {
            Format = RenderFormat.Tiff,
            LayoutDocument = new() { Pages = [MakePage(25.4, 12.7, "#FF0000"), MakePage(12.7, 25.4, "#0000FF")] },
        });
        Assert.Equal("image/tiff", result.ContentType);
        var bytes = result.Content;
        int ReadInt(int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
        int ReadShort(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
        int directory = ReadInt(4);
        foreach (var (width, height, color) in new[] { (96, 48, new byte[] { 255, 0, 0 }), (48, 96, new byte[] { 0, 0, 255 }) })
        {
            Assert.InRange(directory, 8, bytes.Length - 2);
            int count = ReadShort(directory);
            var tags = Enumerable.Range(0, count).Select(i => directory + 2 + i * 12)
                .ToDictionary(offset => ReadShort(offset), offset => ReadInt(offset + 8));
            Assert.Equal(width, tags[256]);
            Assert.Equal(height, tags[257]);
            Assert.Equal(width * height * 3, tags[279]);
            Assert.Equal(color, bytes.AsSpan(tags[273], 3).ToArray());
            Assert.Equal(color, bytes.AsSpan(tags[273] + tags[279] - 3, 3).ToArray());
            directory = ReadInt(directory + 2 + 12 * count);
        }
        Assert.Equal(0, directory);
    }

    /// <summary>HTML 会舍入至小数点后三位，浏览器和本机仍须按完整精度为每张纸分配像素。</summary>
    [Fact]
    public void PaperSizesPreserveSubPixelRoundingAcrossPages()
    {
        var first = new ReportLayoutPage { Width = LayoutUnitConverter.PixelsToMillimeters(96.0001), Height = 25.4 };
        var second = new ReportLayoutPage { Width = 25.4, Height = first.Width };
        var image = PngReportExporter.MeasureRaster([first, second], RenderFormat.WebP, null);
        Assert.Equal((97, 217), (image.Width, image.Height));
        Assert.Equal(new[] { 97, 96, 96, 97 }, image.PaperSizes);
        var paper = PngReportExporter.MeasureRaster([first, second], RenderFormat.Png, new() { TruncatePaperPixels = true });
        Assert.Equal((96, 192), (paper.Width, paper.Height));
        Assert.Equal(new[] { 96, 96, 96, 96 }, paper.PaperSizes);
    }

    /// <summary>无效或不可分配的纸张在进入图形库或浏览器之前失败。</summary>
    /// <param name="millimeters">无效纸宽或超过一页像素总量的纸宽。</param>
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1)]
    [InlineData(double.MaxValue)]
    [InlineData(1000000)]
    public void RejectsInvalidRasterDimensions(double millimeters)
    {
        var page = new ReportLayoutPage { Width = millimeters, Height = 25.4 };
        Assert.Throws<ReportRenderingException>(() => PngReportExporter.MeasureRaster([page], RenderFormat.Bmp, null));
    }

    /// <summary>使用同一份模板分别验证服务端下载和设计器实际下载内容，编辑后旧链接必须立即失效。</summary>
    /// <param name="format">新接入的导出格式。</param>
    /// <returns>服务端生成、设计器生成和解码验证任务。</returns>
    [Theory]
    [InlineData(RenderFormat.Json)]
    [InlineData(RenderFormat.Jpeg)]
    [InlineData(RenderFormat.WebP)]
    [InlineData(RenderFormat.Bmp)]
    [InlineData(RenderFormat.Tiff)]
    public async Task HostAndDesignerPublishMatchingDownloads(RenderFormat format)
    {
        const string template = "<Report><ReportPage Name='P'><ReportTitleBand Name='T' Height='40'><TextObject Name='Label' Text='item' Width='80' Height='30'/></ReportTitleBand></ReportPage></Report>";
        var file = await new ServerReportRenderService().ExportDataOrImageAsync(new()
        {
            TemplateContent = template, TemplateFileName = "test.frx",
        }, format);
        Assert.Equal("report." + format.ToString().ToLowerInvariant(), file.FileName);
        var state = new DesignerState();
        state.AddText();
        // 复用设计器内部命令和下载集合，不为测试额外发布界面实现细节。
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var command = typeof(DesignerState).GetMethod("ExportAdditionalDataUrlAsync", flags)!;
        var url = await (Task<string>)command.Invoke(state, [format])!;
        var downloads = Assert.IsAssignableFrom<IReadOnlyDictionary<RenderFormat, string>>(
            typeof(DesignerState).GetProperty("AdditionalDownloads", flags)!.GetValue(state));
        Assert.StartsWith("data:" + file.ContentType + ";base64,", url);
        Assert.Equal(url, downloads[format]);
        foreach (var bytes in new[] { file.Content, Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]) })
        {
            if (format == RenderFormat.Json)
            {
                using var data = JsonDocument.Parse(bytes);
                Assert.Equal("ArtsReport.Data", data.RootElement.GetProperty("format").GetString());
                Assert.NotEmpty(data.RootElement.GetProperty("pages").EnumerateArray());
            }
            else if (format == RenderFormat.Tiff)
            {
                Assert.True(bytes.AsSpan().StartsWith(new byte[] { 73, 73, 42, 0 }));
                Assert.Equal("image/tiff", file.ContentType);
            }
            else
            {
                using var decoded = SKBitmap.Decode(bytes);
                Assert.NotNull(decoded);
                Assert.True(decoded.Width > 0 && decoded.Height > 0);
            }
        }
        state.AddText();
        Assert.Empty(downloads);
    }
}

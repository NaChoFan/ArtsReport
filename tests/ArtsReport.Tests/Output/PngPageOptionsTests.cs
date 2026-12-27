using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Output;

/// <summary>验证纸面位图的物理像素、密度、输出条件和分配上限。</summary>
public sealed class PngPageOptionsTests
{
    /// <summary>旧版按设计单位而非物理毫米取整，覆盖常规、半页和长卷纸。</summary>
    [Theory]
    [InlineData(210, 297, 2480, 3508)]
    [InlineData(210.1, 148.1, 2481, 1749)]
    [InlineData(110, 1000, 1299, 11812)]
    public async Task LegacyExportUsesDesignUnits(double width, double height, int pixelWidth, int pixelHeight)
    {
        var result = await new PngReportExporter().RenderAsync(new()
        {
            Format = RenderFormat.Png,
            FormatOptions = new PngPageOptions { Resolution = 300, UseLegacyPaperPixels = true },
            LayoutDocument = new() { Pages = [new() { Width = width, Height = height }] },
        });
        using var codec = SKCodec.Create(new MemoryStream(result.Content));
        Assert.Equal((pixelWidth, pixelHeight), (codec.Info.Width, codec.Info.Height));
    }

    /// <summary>贴纸边的中心线在 96 DPI 时刚过第 96 像素。若先取整再放大到 300 DPI，整笔会落在纸外。</summary>
    /// <param name="table">用相接的六行表格或独立直线构成右沿和下沿。</param>
    /// <returns>完成实际 PNG 生成并逐点检查最外侧像素的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhysicalPagePreservesRightAndBottomStrokes(bool table)
    {
        const double size = 25.41;
        LayoutBand band = new();
        if (table)
        {
            TableLayoutContent grid = new() { ColumnWidths = [size] };
            for (int index = 0; index < 6; index++)
                grid.Rows.Add(new() { Height = size / 6, Cells = [new() { BorderLines = ReportBorderLines.Right | ReportBorderLines.Bottom }] });
            band.Components.Add(new() { Bounds = new(0, 0, size, size), Content = grid });
        }
        else
        {
            band.Components.Add(new() { Bounds = new(size, 0, 0, size), Content = new LineLayoutContent { Diagonal = false, StrokeWidth = .75 } });
            band.Components.Add(new() { Bounds = new(0, size, size, 0), Content = new LineLayoutContent { Diagonal = false, StrokeWidth = .75 } });
        }
        var result = await new PngReportExporter().RenderAsync(new()
        {
            Format = RenderFormat.Png, FormatOptions = new PngPageOptions { Resolution = 300 },
            LayoutDocument = new() { Pages = [new() { Width = size, Height = size, Bands = [band] }] },
        });
        using var bitmap = SKBitmap.Decode(result.Content);
        Assert.NotNull(bitmap);
        Assert.Equal((301, 301), (bitmap.Width, bitmap.Height));
        for (int index = 1; index < 299; index++)
        {
            Assert.True(bitmap.GetPixel(300, index).Red < 160, $"右边线在第 {index} 行中断。");
            Assert.True(bitmap.GetPixel(index, 300).Red < 160, $"下边线在第 {index} 列中断。");
        }
    }

    /// <summary>从毫米直接计算 300 DPI 像素，纸面无灰条；输出用途独立于分辨率设置。</summary>
    /// <param name="purpose">同一份准备页面上分别应用的导出或打印条件。</param>
    /// <returns>实际 PNG 编码、密度校验和像素解码的验证任务。</returns>
    [Theory]
    [InlineData(RenderPurpose.Export)]
    [InlineData(RenderPurpose.Print)]
    public async Task PaperResolutionHonorsPurpose(RenderPurpose purpose)
    {
        var page = new ReportLayoutPage
        {
            Width = 25.401, Height = 12.7,
            Bands = [new() { Components =
            [
                new() { Bounds = new(12.7, 0, 12.7, 12.7), Background = "#FF0000", Printable = false },
                new() { Bounds = new(12.7, 0, 12.7, 12.7), Background = "#0000FF", Exportable = false }
            ] }]
        };
        var result = await new PngReportExporter().RenderAsync(new()
        {
            Format = RenderFormat.Png, Purpose = purpose,
            FormatOptions = new PngPageOptions { Resolution = 300 },
            LayoutDocument = new() { Pages = [page, page] }
        });

        // IHDR 后紧接完整 pHYs：双向每米 11811 像素，单位为米，末四字节为独立校验值。
        Assert.Equal("000000097048597300002E2300002E230178A53F76", Convert.ToHexString(result.Content, 33, 21));
        using var bitmap = SKBitmap.Decode(result.Content);
        Assert.NotNull(bitmap);
        Assert.Equal((301, 300), (bitmap.Width, bitmap.Height));
        var expected = purpose == RenderPurpose.Export ? SKColors.Red : SKColors.Blue;
        Assert.Equal(SKColors.White, bitmap.GetPixel(60, 75));
        Assert.Equal(expected, bitmap.GetPixel(225, 149));
        Assert.Equal(expected, bitmap.GetPixel(225, 150));
        Assert.Equal(expected, bitmap.GetPixel(225, 299));
    }

    /// <summary>无效分辨率和超出 1.2 亿像素预算的纸面在位图分配前失败。</summary>
    /// <param name="resolution">正方形一英寸纸面请求的每英寸像素数。</param>
    /// <returns>验证抛出统一渲染异常的任务。</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(12000)]
    public async Task RejectsUnsafeResolution(int resolution)
    {
        await Assert.ThrowsAsync<ReportRenderingException>(() => new PngReportExporter().RenderAsync(new()
        {
            Format = RenderFormat.Png, FormatOptions = new PngPageOptions { Resolution = resolution },
            LayoutDocument = new() { Pages = [new() { Width = 25.4, Height = 25.4 }] }
        }));
    }
}

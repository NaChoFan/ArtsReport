using ArtsReport.Export.Common.Images;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Output;

/// <summary>只构造小型行缓冲和纸面描述，检查打印与绘图输出的额度在分配、读取像素之前生效。</summary>
public sealed class PrintOutputBudgetTests
{
    /// <summary>首行包含三个颜色不同的实心段。只允许两个时，扫描本行就应终止，不能等到第二行。</summary>
    [Fact]
    public void StopsAtFirstExcessiveRunBeforeReadingNextRow()
    {
        int reads = 0;
        byte[] row = [0, 0, 0, 255, 255, 0, 0, 255, 0, 0, 0, 255];
        RasterPaper page = new(3, 2, _ => { reads++; return row; }, true);
        var error = Assert.Throws<ReportRenderingException>(() => PlotDocument.Rectangles(page, false, 2, default).ToArray());
        Assert.Contains("色块", error.Message);
        Assert.Equal(1, reads);
    }

    /// <summary>相同色段连续向下延长不重复计费。行位置变化时即使前一色块尚未输出也要扣费。</summary>
    [Fact]
    public void CountsOnlyNewRectanglesAcrossScanLines()
    {
        byte[] left = [0, 0, 0, 255, 255, 255, 255, 255];
        byte[] right = [255, 255, 255, 255, 0, 0, 0, 255];
        RasterPaper page = new(2, 3, y => y < 2 ? left : right, true);
        Assert.Throws<ReportRenderingException>(() => PlotDocument.Rectangles(page, true, 1, default).ToArray());
        var blocks = PlotDocument.Rectangles(page, true, 2, default).ToArray();
        Assert.Equal(2, blocks.Length);
        Assert.Equal((0, 0, 1, 2, 0), blocks[0]);
        Assert.Equal((1, 2, 2, 3, 0), blocks[1]);
    }

    /// <summary>64 张 1024 方形纸面的总像素低于画布上限，转成 PS 或带 TIFF 的 PPML 后均超过 256 MiB。</summary>
    /// <param name="ppml">为真时测试 Base64 资源，为假时测试十六进制流。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsExpandedFileBeforeReadingAnyPaper(bool ppml)
    {
        RasterPaper page = new(1024, 1024, _ => throw new InvalidOperationException("超限时不应读取任何像素。"), true);
        RasterPaper[] papers = Enumerable.Repeat(page, 64).ToArray();
        var error = Assert.Throws<ReportRenderingException>(() => ppml
            ? FixedPagePackage.Ppml(papers, default)
            : PrintStreamWriter.Write(papers, false, default));
        Assert.Contains("256 MiB", error.Message);
        Assert.Contains(ppml ? "PPML" : "PostScript", error.Message);
    }

    /// <summary>无色段的白纸不占用已经耗尽的色块额度，取消则必须优先结束读取。</summary>
    [Fact]
    public void WhitePaperNeedsNoRectangleAndHonorsCancellation()
    {
        byte[] row = [255, 255, 255, 255];
        RasterPaper page = new(1, 1, _ => row, true);
        Assert.Empty(PlotDocument.Rectangles(page, false, 0, default));
        using CancellationTokenSource stop = new();
        RasterPaper cancelled = new(1, 1, _ => { stop.Cancel(); return row; }, true);
        Assert.Throws<OperationCanceledException>(() => PlotDocument.Rectangles(cancelled, false, 0, stop.Token).ToArray());
    }
}

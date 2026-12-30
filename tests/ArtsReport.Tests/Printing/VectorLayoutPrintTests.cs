using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;
using SkiaSharp;

namespace ArtsReport.Tests.Printing;

/// <summary>离线检查两类打印作业的边界，不打开对话框或向系统提交。</summary>
public sealed class VectorLayoutPrintTests
{
    /// <summary>布局入口不需要文件，也不能在缺少布局时退回 PDF。原有文件入口仍默认要求文件路径。</summary>
    [Fact]
    public async Task LayoutAndPdfValidateIndependentInputs()
    {
        PlatformPrintService service = new(new PlatformPrintServiceOptions { EnableSystemPrinting = false });
        PrintJob job = new() { ContentKind = PrintJobContentKind.Layout };
        await Assert.ThrowsAsync<PrintException>(() => service.PrintAsync(job));
        job.Layout = new() { Pages = [new() { Width = 210, Height = 297 }] };
        var result = await service.PrintAsync(job);
        Assert.False(result.Success);
        Assert.Contains("安全占位", result.Message);

        PrintJob file = new() { Layout = job.Layout };
        Assert.Equal(PrintJobContentKind.Pdf, file.ContentKind);
        var error = await Assert.ThrowsAsync<PrintException>(() => service.PrintAsync(file));
        Assert.Contains("文件路径", error.Message);
        Assert.DoesNotContain("Layout", System.Text.Json.JsonSerializer.Serialize(job));
    }

    /// <summary>每组黑条按物理坐标发送独立轮廓，不创建任何图像。页面和条码都有自己的裁剪。</summary>
    [Fact]
    public void BarcodeRetainsPhysicalModuleGeometry()
    {
        var page = new ReportLayoutPage
        {
            Width = 210, Height = 297,
            Bands = [new() { Components = [new()
            {
                ComponentKind = "Barcode", Bounds = new(25.4, 12.7, 25.4, 12.7),
                Content = new BarcodeLayoutContent { Modules = [true, false, true, false], ShowText = false },
            }] }],
        };
        using var output = new StringWriter { NewLine = "\n" };
        LayoutPagePainter.Draw(new CupsPostScriptSurface(output, default), page);
        string job = output.ToString();
        Assert.DoesNotContain("image", job);
        Assert.Equal(2, job.Split('\n').Count(line => line == "fill"));
        Assert.Contains("72 36 moveto", job);
        Assert.Contains("108 36 moveto", job);
        Assert.Equal(2, job.Split('\n').Count(line => line == "clip newpath"));
    }

    /// <summary>二次曲线与圆弧转换后仍以三次曲线抵达原始端点，空洞不与外轮廓相连。</summary>
    [Fact]
    public void CurvesKeepEndpointsAndIndependentContours()
    {
        using var path = new SKPath();
        path.MoveTo(0, 0);
        path.QuadTo(3, 6, 6, 0);
        path.Close();
        path.AddCircle(10, 10, 2);
        List<SKPoint> starts = [];
        List<(SKPoint First, SKPoint Second, SKPoint End)> curves = [];
        int closed = 0;
        PrintPath.Visit(path, starts.Add, _ => { }, (a, b, c) => curves.Add((a, b, c)), () => closed++);
        Assert.Equal(2, closed);
        Assert.Equal(2, starts.Count);
        Assert.Equal((new SKPoint(2, 4), new SKPoint(4, 4), new SKPoint(6, 0)), curves[0]);
        Assert.True(curves.Count > 4);
        Assert.Equal(starts[1], curves[^1].End);
    }
}

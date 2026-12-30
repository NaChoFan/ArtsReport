using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;
using SkiaSharp;

namespace ArtsReport.Tests.Printing;

/// <summary>通过替身检查传给 CUPS 的完整矢量作业，不连接打印服务，也不依赖本地 PostScript 解释器。</summary>
public sealed class CupsLayoutPrintTests
{
    /// <summary>一次提交所有页面，保持各页尺寸、文字轮廓和份数。标题或报表文字不得作为指令拼入。</summary>
    [Fact]
    public async Task LayoutSubmitsOneCompleteVectorJob()
    {
        int calls = 0;
        string? path = null;
        const string name = "清单 & (showpage)";
        var backend = new CupsPrintBackend((start, _) =>
        {
            calls++;
            path = start.ArgumentList[^1];
            Assert.Equal("lp", Path.GetFileName(start.FileName));
            Assert.False(start.UseShellExecute);
            Assert.Equal(new[] { "-d", "Office/Receipt", "-n", "2", "-t", name, "--", path }, start.ArgumentList);
            Assert.EndsWith(".ps", path);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            string job = reader.ReadToEnd();
            Assert.StartsWith("%!PS-Adobe-3.0\n%%Pages: 2\n", job);
            Assert.Contains("%%Page: 1 1\n", job);
            Assert.Contains("%%Page: 2 2\n", job);
            Assert.Contains("/PageSize [288 144]", job);
            Assert.Contains("/PageSize [144 288]", job);
            Assert.Contains("0 144 translate 1 -1 scale", job);
            Assert.Contains(" moveto\n", job);
            Assert.Contains(" curveto\n", job);
            Assert.Contains("fill\n", job);
            Assert.DoesNotContain("colorimage", job);
            Assert.DoesNotContain("%PDF", job);
            Assert.DoesNotContain("(showpage)", job);
            Assert.Equal(2, job.Split('\n').Count(line => line == "showpage"));
            Assert.EndsWith("showpage\n%%EOF\n", job);
            return Task.FromResult((0, "request id is Office-81 (1 file(s))", ""));
        });
        var options = new PrintOptions { PrinterName = "Office/Receipt", Copies = 2 };
        var result = await backend.PrintLayoutAsync(CreateLayout(), name, options, CancellationToken.None);
        Assert.Equal(1, calls);
        Assert.True(result.Success);
        Assert.Contains("Office-81", result.Message);
        Assert.False(File.Exists(path));
    }

    /// <summary>无指定设备时保留 CUPS 默认目标，拒绝作业后不重试、不改走其他格式。</summary>
    [Fact]
    public async Task RejectionDoesNotTriggerAnotherJob()
    {
        int calls = 0;
        string? path = null;
        var backend = new CupsPrintBackend((start, _) =>
        {
            calls++;
            path = start.ArgumentList[^1];
            Assert.Equal(new[] { "-n", "1", "-t", "ArtsReport", "--", path }, start.ArgumentList);
            return Task.FromResult((1, "", "lp: Unsupported document format"));
        });
        var error = await Assert.ThrowsAsync<PrintException>(() =>
            backend.PrintLayoutAsync(CreateLayout(), "坏标题\n", new(), CancellationToken.None));
        Assert.Contains("lp 退出码 1", error.Message);
        Assert.Contains("PostScript", error.Message);
        Assert.Equal(1, calls);
        Assert.False(File.Exists(path));
    }

    /// <summary>预取消、无页面、无效选项或末页绘制失败都不能启动 lp。</summary>
    [Fact]
    public async Task IncompleteLayoutNeverStartsClient()
    {
        var backend = new CupsPrintBackend((_, _) => throw new InvalidOperationException("不应提交作业。"));
        var layout = CreateLayout();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backend.PrintLayoutAsync(layout, "", new(), new(true)));
        await Assert.ThrowsAsync<PrintException>(() => backend.PrintLayoutAsync(new(), "", new(), CancellationToken.None));
        await Assert.ThrowsAsync<PrintException>(() => backend.PrintLayoutAsync(layout, "", new() { Copies = 0 }, CancellationToken.None));
        layout.Pages[1].Height = double.NaN;
        await Assert.ThrowsAsync<PrintException>(() => backend.PrintLayoutAsync(layout, "", new(), CancellationToken.None));
    }

    /// <summary>偶奇裁剪、填色、图元旋转和贝塞尔曲线均以独立指令留在作业中。</summary>
    [Fact]
    public void GeometryKeepsClipRulesAndCurves()
    {
        using var output = new StringWriter { NewLine = "\n" };
        var surface = new CupsPostScriptSurface(output, CancellationToken.None);
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.MoveTo(1.5f, 2);
        path.CubicTo(2, 3, 4, 5, 6, 7);
        path.LineTo(1, 8);
        path.Close();
        surface.Save();
        surface.Rotate(90);
        surface.Clip(path);
        surface.Fill(path, SKColors.Red);
        surface.Restore();
        string job = output.ToString();
        Assert.StartsWith("gsave\n90 rotate\n", job);
        Assert.Contains("1.5 2 moveto\n2 3 4 5 6 7 curveto\n1 8 lineto\nclosepath", job);
        Assert.Contains("eoclip newpath\n", job);
        Assert.EndsWith("1 0 0 setrgbcolor\neofill\ngrestore\n", job);
    }

    /// <summary>原始图片按源像素行输出，顶部朝上，透明像素按白纸处理。显示尺寸不影响输出分辨率。</summary>
    [Fact]
    public void ImageUsesOriginalPixelsInTopDownOrder()
    {
        using var output = new StringWriter { NewLine = "\n" };
        var surface = new CupsPostScriptSurface(output, CancellationToken.None);
        using var bitmap = new SKBitmap(2, 2);
        bitmap.SetPixel(0, 0, SKColors.Red);
        bitmap.SetPixel(1, 0, SKColors.Blue);
        bitmap.SetPixel(0, 1, SKColors.Black);
        bitmap.SetPixel(1, 1, SKColors.Transparent);
        using var image = SKImage.FromBitmap(bitmap);
        surface.DrawImage(image, SKRect.Create(2, 3, 40, 50), 255);
        string job = output.ToString();
        Assert.Contains("2 3 translate\n40 50 scale\n", job);
        Assert.Contains("2 2 8 [2 0 0 2 0 0]", job);
        Assert.EndsWith("colorimage\nFF00000000FF\n000000FFFFFF\ngrestore\n", job);
    }

    /// <summary>不透明源图仍须应用水印设置的不透明度，白色纸面与半透明黑色混合成灰色。</summary>
    [Fact]
    public void OpaqueImageHonorsWatermarkOpacity()
    {
        using var output = new StringWriter { NewLine = "\n" };
        var surface = new CupsPostScriptSurface(output, CancellationToken.None);
        using var bitmap = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.Black);
        using var image = SKImage.FromBitmap(bitmap);
        surface.DrawImage(image, SKRect.Create(10, 20), 128);
        Assert.EndsWith("colorimage\n7F7F7F\ngrestore\n", output.ToString());
    }

    /// <summary>使用两种纸张方向，正文刻意包含 PostScript 运算符，验证字形轮廓绘制。</summary>
    /// <returns>没有图片的两页布局。</returns>
    private static ReportLayoutDocument CreateLayout() => new()
    {
        Pages =
        [
            new()
            {
                PageNumber = 1, Width = 101.6, Height = 50.8,
                Bands =
                [
                    new()
                    {
                        Bounds = new(5, 5, 90, 20),
                        Components =
                        [
                            new()
                            {
                                ComponentKind = "Text", Bounds = new(5, 5, 80, 15), FontSize = 12,
                                Content = new TextLayoutContent { Text = "O (showpage)" }
                            }
                        ]
                    }
                ]
            },
            new() { PageNumber = 2, Width = 50.8, Height = 101.6 }
        ]
    };
}

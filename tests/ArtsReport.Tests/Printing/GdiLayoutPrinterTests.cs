using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Runtime.Versioning;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;
using SkiaSharp;

namespace ArtsReport.Tests.Printing;

/// <summary>使用替身队列、内存轮廓和局部取样窗口验证 Windows 布局打印，不创建系统打印作业。</summary>
[SupportedOSPlatform("windows6.1")]
public sealed class GdiLayoutPrinterTests
{
    /// <summary>取消、非法份数及空文档不访问队列。指定队列已移除时也不能改投默认打印机。</summary>
    [Fact]
    public async Task RejectsInvalidRequestsBeforeOpeningPrinter()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        var discovery = new QueueDiscoveryStub(new PrinterInfo { Name = "默认设备", IsDefault = true });
        var printer = new WindowsLayoutPrinter(discovery, allowInteractive: true);
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 210, Height = 297 }] };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            printer.PrintAsync(layout, "预取消", new(), new CancellationToken(true)));
        await Assert.ThrowsAsync<PrintException>(() =>
            printer.PrintAsync(layout, "份数错误", new() { Copies = 0 }, CancellationToken.None));
        await Assert.ThrowsAsync<PrintException>(() =>
            printer.PrintAsync(new(), "空布局", new(), CancellationToken.None));
        Assert.Equal(0, discovery.Calls);
        var error = await Assert.ThrowsAsync<PrintException>(() =>
            printer.PrintAsync(layout, "缺失队列", new() { PrinterName = "已移除" }, CancellationToken.None));
        Assert.Contains("找不到所选打印机", error.Message);
        Assert.Equal(1, discovery.Calls);
    }

    /// <summary>桌面打印允许驱动选择文件，后台仍拒绝相同的队列。实体设备和故障队列在两种模式下行为一致。</summary>
    [Fact]
    public void OnlyInteractiveHostsCanUseVirtualQueues()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        var discovery = new QueueDiscoveryStub();
        var desktop = new WindowsLayoutPrinter(discovery, allowInteractive: true);
        var background = new WindowsLayoutPrinter(discovery, allowInteractive: false);
        var pdf = WindowsQueueGuard.Classify(0, 0, "PORTPROMPT:", "Microsoft Print To PDF");
        desktop.ValidateQueue(pdf);
        Assert.Contains("保存位置", Assert.Throws<PrintException>(() => background.ValidateQueue(pdf)).Message);
        foreach (var printer in new[] { desktop, background })
        {
            printer.ValidateQueue(WindowsQueueKind.Direct);
            Assert.Throws<PrintException>(() => printer.ValidateQueue(WindowsQueueKind.Unavailable));
        }
        Assert.Equal(0, discovery.Calls);
    }

    /// <summary>驱动纸型编号随横竖混排保留，自定义票据以百分之一英寸上报，非法尺寸在打印前拒绝。</summary>
    [Fact]
    public void ChoosesDriverPaperAndOrientationForEachPage()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        var a4 = new PaperSize("驱动 A4", 827, 1169);
        var portrait = WindowsLayoutPrinter.SelectPaper(new() { Width = 210, Height = 297 }, [a4]);
        var landscape = WindowsLayoutPrinter.SelectPaper(new() { Width = 297, Height = 210 }, [a4]);
        Assert.Same(a4, portrait.Paper);
        Assert.False(portrait.Landscape);
        Assert.Same(a4, landscape.Paper);
        Assert.True(landscape.Landscape);
        var ticket = WindowsLayoutPrinter.SelectPaper(new() { Width = 50.8, Height = 76.2 }, [a4]);
        Assert.Equal(200, ticket.Paper.Width);
        Assert.Equal(300, ticket.Paper.Height);
        Assert.Throws<PrintException>(() => WindowsLayoutPrinter.SelectPaper(new() { Width = double.NaN, Height = 297 }, [a4]));
    }

    /// <summary>轮廓能保留贝塞尔段、子路径和奇偶填充的字形孔洞，避免打印时将字形展平成折线。</summary>
    [Fact]
    public void GlyphCurvesAndHolesRemainVectorPaths()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddRect(new SKRect(0, 0, 50, 50));
        path.AddCircle(25, 25, 10);
        using var outline = GdiPrintSurface.CreatePath(path);
        Assert.Equal(FillMode.Alternate, outline.FillMode);
        Assert.Contains(outline.PathTypes, type => (type & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Bezier);
        Assert.True(outline.IsVisible(5, 5));
        Assert.False(outline.IsVisible(25, 25));
    }

    /// <summary>在左上角的微小内存窗口取样，验证毫米布局、磅绘图及设备硬边距换算只执行一次。</summary>
    /// <param name="dpi">模拟的设备分辨率，用于检查不同 DPI 下的物理位置。</param>
    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    public void LayoutPaintsAtPhysicalOffsetAndRestoresDeviceState(int dpi)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        var page = new ReportLayoutPage
        {
            Width = 210, Height = 297,
            Bands = [new() { Bounds = new(12.7, 15.24, 5.08, 7.62), Background = "#ff0000" }]
        };
        using var window = new Bitmap(96, 96);
        window.SetResolution(dpi, dpi);
        using var graphics = Graphics.FromImage(window);
        graphics.PageUnit = GraphicsUnit.Pixel;
        GdiPrintSurface.DrawPage(graphics, page, 30, 50);
        Assert.Equal(GraphicsUnit.Pixel, graphics.PageUnit);
        int left = dpi / 5, top = dpi / 10;
        Assert.Equal(Color.Red.ToArgb(), window.GetPixel(left + 3, top + 3).ToArgb());
        Assert.NotEqual(Color.Red.ToArgb(), window.GetPixel(left - 3, top + 3).ToArgb());
        Assert.NotEqual(Color.Red.ToArgb(), window.GetPixel(left + 3, top - 3).ToArgb());
        Assert.NotEqual(Color.Red.ToArgb(), window.GetPixel(left * 2 + 3, top + 3).ToArgb());
    }

    /// <summary>局部变换与裁剪只作用于源图片，原始颜色和组件透明度正确合成，随后绘图不继承剪裁。</summary>
    [Fact]
    public void ClipsAndCompositesOnlyTheEmbeddedImage()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return;
        using var window = new Bitmap(50, 50);
        using var graphics = Graphics.FromImage(window);
        graphics.PageUnit = GraphicsUnit.Pixel;
        graphics.Clear(Color.White);
        var surface = new GdiPrintSurface(graphics);
        using var pixels = new SKBitmap(2, 2);
        pixels.Erase(SKColors.Red);
        using var image = SKImage.FromBitmap(pixels);
        using var clip = new SKPath();
        clip.AddRect(new SKRect(0, 0, 10, 10));
        surface.Save();
        surface.Translate(30, 5);
        surface.Rotate(90);
        surface.Scale(2, 2);
        surface.Clip(clip);
        surface.DrawImage(image, new SKRect(0, 0, 20, 20), 128);
        surface.Restore();
        surface.Fill(clip, SKColors.Blue);
        Assert.Equal(Color.Blue.ToArgb(), window.GetPixel(5, 5).ToArgb());
        var blended = window.GetPixel(15, 20);
        Assert.Equal(255, blended.R);
        Assert.InRange((int)blended.G, 125, 129);
        Assert.InRange((int)blended.B, 125, 129);
        Assert.Equal(Color.White.ToArgb(), window.GetPixel(15, 30).ToArgb());
    }
}

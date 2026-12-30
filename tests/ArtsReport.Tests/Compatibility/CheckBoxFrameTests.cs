using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility;

/// <summary>按相同物理位置核对独立复选框，约束 PNG 与 PDF 不重复绘制边框并正确区分空白和勾选。</summary>
public sealed class CheckBoxFrameTests
{
    /// <summary>独立符号在原生路径中也应保留命名颜色，并随组件短边放大。</summary>
    /// <param name="pdf">使用 PDF 组件绘制入口或 PNG 导出器。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedInkCoversCenterAndBothArms(bool pdf)
    {
        LayoutComponent component = new()
        {
            ComponentKind = nameof(CheckBoxObject),
            Bounds = new(2.032, 2.032, 5.08, 5.08),
            Content = new CheckBoxLayoutContent
            {
                IsChecked = true, CheckedSymbol = CheckBoxCheckedSymbol.Plus, CheckColor = "DarkOrange",
            },
        };
        using var bitmap = await PaintAsync(component, pdf);
        foreach (var (x, y) in new[] { (54, 54), (38, 54), (70, 54), (54, 38), (54, 70) })
            Assert.Equal(SKColors.DarkOrange, bitmap.GetPixel(x, y));
    }

    /// <summary>在三百 DPI 下分别统计标记中心、边线和二者之间的像素，避免错误内框被勾选像素掩盖。</summary>
    /// <param name="pdf">真时使用 PDF 的实际组件绘制入口，否则解码位图导出结果。</param>
    /// <param name="border">模板是否指定四条边。</param>
    /// <param name="selected">本次准备是否勾选。</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task StandaloneSymbolUsesOnlyTheDeclaredBorder(bool pdf, bool border, bool selected)
    {
        LayoutComponent component = new()
        {
            ComponentKind = nameof(CheckBoxObject),
            Bounds = new(2.032, 2.032, 5.08, 5.08),
            Content = new CheckBoxLayoutContent { IsChecked = selected },
            BorderLines = border ? ReportBorderLines.All : ReportBorderLines.None,
        };
        using var bitmap = await PaintAsync(component, pdf);
        // 标记中心在 (54,54)，外边线离中心 30 像素，跨输出端留 4 像素的线宽容差。
        int frame = 0, middle = 0, mark = 0;
        for (int y = 15; y < 93; y++)
        for (int x = 15; x < 93; x++)
        {
            if (bitmap.GetPixel(x, y).Red >= 128) continue;
            int distance = Math.Max(Math.Abs(x - 54), Math.Abs(y - 54));
            if (distance >= 26) frame++;
            else if (distance >= 19) middle++;
            else mark++;
        }
        Assert.Equal(border, frame > 0);
        Assert.Equal(0, middle);
        Assert.Equal(selected, mark > 0);
    }

    /// <summary>在白色页面上绘制单个独立复选框，统一两种输出的分辨率。</summary>
    /// <param name="item">已冻结的勾选状态和边框属性。</param>
    /// <param name="pdf">指定要验证的绘图通路。</param>
    /// <returns>由调用者释放的像素图。</returns>
    private static async Task<SKBitmap> PaintAsync(LayoutComponent item, bool pdf)
    {
        if (pdf)
        {
            SKBitmap bitmap = new(120, 120);
            using SKCanvas canvas = new(bitmap);
            canvas.Clear(SKColors.White);
            canvas.Scale(300f / 72f);
            SkiaPdfWriter.DrawComponent(canvas, item, SKPoint.Empty);
            canvas.Flush();
            return bitmap;
        }
        RenderContext context = new()
        {
            Format = RenderFormat.Png,
            FormatOptions = new PngPageOptions { Resolution = 300 },
            LayoutDocument = new() { Pages = [new() { Width = 10.16, Height = 10.16, Bands = [new() { Components = [item] }] }] },
        };
        return SKBitmap.Decode((await new PngReportExporter().RenderAsync(context)).Content);
    }
}

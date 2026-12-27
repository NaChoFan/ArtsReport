using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Barcodes;

/// <summary>从正式准备和PNG/PDF生产绘制入口检查模块像素；不以文件签名替代条码图形验收。</summary>
public sealed class BarcodeRasterTests
{
    /// <summary>四种现有编码的全部模块中心必须与准备结果一致，PDF使用同一生产绘制入口。</summary>
    [Theory]
    [InlineData(BarcodeKind.Code128, "HIS-20261028", false)]
    [InlineData(BarcodeKind.Code39, "HIS-20261028", false)]
    [InlineData(BarcodeKind.Ean13, "6901234567892", false)]
    [InlineData(BarcodeKind.QrCode, "HIS-20261028", false)]
    [InlineData(BarcodeKind.Code128, "HIS-20261028", true)]
    [InlineData(BarcodeKind.Code39, "HIS-20261028", true)]
    [InlineData(BarcodeKind.Ean13, "6901234567892", true)]
    [InlineData(BarcodeKind.QrCode, "HIS-20261028", true)]
    public async Task PreparedModulesReachActualPixels(BarcodeKind kind, string value, bool pdf)
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"name\":\"P\"}]}");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 40,
            Components = [new BarcodeObject { Name = "Code", Kind = kind, Value = value, Width = 60, Height = 30, ShowText = false }] });
        await report.PrepareAsync();
        var component = report.PreparedPages!.Pages[0].Bands[0].Components[0];
        var barcode = Assert.IsType<BarcodeLayoutContent>(component.Content);
        Assert.Null(barcode.DiagnosticMessage); Assert.Contains(true, barcode.Modules); Assert.Contains(false, barcode.Modules);
        // 每模块四个像素，整数边界排除低分辨率抽样混叠；宽高故意不等以验证二维码居中且不拉伸。
        int columns = barcode.MatrixSize > 0 ? barcode.MatrixSize : barcode.Modules.Count;
        int width = columns * 4, height = barcode.MatrixSize > 0 ? width + 24 : 60;
        double units = pdf ? 72d / 25.4 : 96d / 25.4;
        component.Bounds = new(12 / units, 12 / units, width / units, height / units);
        using SKBitmap bitmap = await Raster(component, pdf, width + 24, height + 24, units);
        for (int index = 0; index < barcode.Modules.Count; index++)
        {
            int x = 12 + (index % columns) * 4 + 2;
            int y = barcode.MatrixSize > 0 ? 24 + (index / columns) * 4 + 2 : 42;
            Assert.Equal(barcode.Modules[index], bitmap.GetPixel(x, y).Red < 128);
        }
        Assert.Equal(SKColors.White, bitmap.GetPixel(5, 5));
        if (barcode.MatrixSize > 0) Assert.Equal(SKColors.White, bitmap.GetPixel(14, 15));
    }

    /// <summary>低高度带说明文字的条码不能把负高度矩形画到组件上方。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShortBarcodeNeverDrawsAboveComponent(bool pdf)
    {
        double units = pdf ? 72d / 25.4 : 96d / 25.4;
        LayoutComponent component = new() { Bounds = new(20 / units, 40 / units, 80 / units, 5 / units),
            Foreground = "#000000", FontFamily = "Arial", FontSize = 10,
            Content = new BarcodeLayoutContent { Modules = [true, false, true, false], Value = "HIS", ShowText = true } };
        using SKBitmap bitmap = await Raster(component, pdf, 120, 70, units);
        for (int y = 0; y < 40; y++) for (int x = 0; x < bitmap.Width; x++)
            Assert.Equal(SKColors.White, bitmap.GetPixel(x, y));
    }

    /// <summary>供各条码回归共用的生产PNG/PDF绘制入口，测试不复制模块绘制算法。</summary>
    internal static async Task<SKBitmap> Raster(LayoutComponent component, bool pdf, int width, int height, double units)
    {
        if (pdf)
        {
            SKBitmap bitmap = new(width, height); using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White);
            SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty); canvas.Flush(); return bitmap;
        }
        var layout = new ReportLayoutDocument { Pages = [new() { Width = width / units, Height = height / units,
            Bands = [new() { Components = [component] }] }] };
        return SKBitmap.Decode((await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
    }

    /// <summary>说明区使用相同的14磅物理高度，保留前景色；不能修改共享准备数据或把说明文字画到条码外。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptionUsesPhysicalUnitsAndPreservesPreparedState(bool pdf)
    {
        double units = pdf ? 72d / 25.4 : 96d / 25.4;
        float scale = pdf ? 1 : 96f / 72;
        var barcode = new BarcodeLayoutContent { Modules = [true, false, true, false], Value = "HIS", ShowText = true };
        LayoutComponent component = new() { Bounds = new(12 / units, 12 / units, 100 / units, 80 / units),
            Foreground = "#AA0022", FontFamily = "Arial", FontSize = 10, Content = barcode };
        using SKBitmap bitmap = await Raster(component, pdf, 130, 110, units);
        int lastBar = (int)Math.Floor(92 - 14 * scale);
        Assert.Equal(new SKColor(0xAA, 0, 0x22), bitmap.GetPixel(16, lastBar - 2));
        Assert.Equal(SKColors.White, bitmap.GetPixel(42, lastBar - 2));
        Assert.Equal(SKColors.White, bitmap.GetPixel(16, lastBar + 2));
        bool captionInk = false;
        for (int y = lastBar + 1; y < 92; y++) for (int x = 40; x < 85; x++)
            captionInk |= bitmap.GetPixel(x, y).Green < 128;
        Assert.True(captionInk); Assert.Same(barcode, component.Content); Assert.Equal("HIS", barcode.Value);
        Assert.Equal(new[] { true, false, true, false }, barcode.Modules); Assert.True(barcode.ShowText);
        for (int y = 93; y < 110; y++) for (int x = 0; x < 130; x++) Assert.Equal(SKColors.White, bitmap.GetPixel(x, y));
    }

    /// <summary>错误矩阵不能因渲染格式不同而静默截断或抛出越界异常，使用明确渲染诊断。</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    [InlineData(false, int.MaxValue)]
    [InlineData(true, int.MaxValue)]
    public async Task InvalidMatrixRejectsBeforeIndexing(bool pdf, int size)
    {
        LayoutComponent component = new() { Bounds = new(5, 5, 20, 20),
            Content = new BarcodeLayoutContent { Modules = [true], MatrixSize = size } };
        await Assert.ThrowsAsync<ReportRenderingException>(() => Raster(component, pdf, 120, 120, pdf ? 72d / 25.4 : 96d / 25.4));
    }
}

using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using SkiaSharp;
using ArtsReport.Compatibility.FastReport;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>直接调用生产PDF绘制入口验证表格边框像素，覆盖选择性边线、原始线宽及合并单元格。</summary>
public sealed class PdfTableBorderTests
{
    /// <summary>16种边框组合的选中边须为红色，未选中边须保持白色，显式None不得被固定全框覆盖。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    public void SelectedEdgesAreDrawnWithCellColor(int flags)
    {
        ReportBorderLines lines = (ReportBorderLines)flags;
        using SKBitmap bitmap = Render(new() { BorderLines = lines, BorderColor = "#FF0000", BorderWidth = 2 });
        foreach (var edge in new[] { (ReportBorderLines.Left, 10d, 14d), (ReportBorderLines.Top, 20d, 10d),
            (ReportBorderLines.Right, 30d, 14d), (ReportBorderLines.Bottom, 20d, 18d) })
        {
            SKColor pixel = bitmap.GetPixel(Pixel(edge.Item2), Pixel(edge.Item3));
            if (lines.HasFlag(edge.Item1)) Assert.True(IsRed(pixel), $"边{edge.Item1}应使用单元格红色，实际{pixel}。");
            else Assert.Equal(SKColors.White, pixel);
        }
    }

    /// <summary>模板线宽是96DPI像素，转磅后在四倍画布测量；非法或超单精度范围回退1像素。</summary>
    [Theory]
    [InlineData(.5, 1.5)] [InlineData(1, 3)] [InlineData(2, 6)]
    [InlineData(double.NaN, 3)] [InlineData(double.PositiveInfinity, 3)] [InlineData(-1, 3)]
    [InlineData(0, 3)] [InlineData(double.MaxValue, 3)]
    public void StrokeWidthIsMeasuredFromProductionPixels(double width, double expectedPixels)
    {
        using SKBitmap bitmap = Render(new() { BorderLines = ReportBorderLines.Top, BorderColor = "#FF0000", BorderWidth = width });
        int center = Pixel(10);
        int count = Enumerable.Range(center - 12, 25).Count(y => IsRed(bitmap.GetPixel(Pixel(20), y)));
        Assert.InRange(count, expectedPixels - 1, expectedPixels + 1);
    }

    /// <summary>未覆盖的单元格边框颜色和线宽应继承组件，而不是固定黑色与固定0.6磅。</summary>
    [Fact]
    public void DefaultCellBorderInheritsComponentColorAndWidth()
    {
        using SKBitmap bitmap = Render(new(), componentColor: "#FF0000", componentWidth: 2);
        Assert.True(IsRed(bitmap.GetPixel(Pixel(20), Pixel(10))));
        int count = Enumerable.Range(Pixel(10) - 12, 25).Count(y => IsRed(bitmap.GetPixel(Pixel(20), y)));
        Assert.InRange(count, 5, 7);
    }

    /// <summary>组件全框不能在最后覆盖单元格显式无框或颜色覆盖，表格外沿仍归单元格所有。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ComponentFrameCannotOverwriteExplicitCellOverride(bool none)
    {
        TableLayoutContent table = new() { Rows = [new() { Height = 8, Cells = [new() {
            BorderLines = none ? ReportBorderLines.None : ReportBorderLines.All, BorderColor = "#FF0000", BorderWidth = 2 }] }] };
        using SKBitmap bitmap = RenderTable(table, 8, "#0000FF", 1, ReportBorderLines.All);
        SKColor pixel = bitmap.GetPixel(Pixel(20), Pixel(10));
        if (none) Assert.Equal(SKColors.White, pixel);
        else Assert.True(IsRed(pixel));
    }

    /// <summary>固定FRX直接导入/保存重开后，生产布局的红色上下边、显式无框和继承蓝框须达到实际绘制像素。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FrxCellBorderOverridesReachProductionPixels(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-table-cell-borders.frx"));
        FrxReportTemplateSerializer serializer = new();
        var report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream stream = new();
            await serializer.WriteAsync(report, stream, new());
            stream.Position = 0;
            report = await serializer.ReadAsync(stream, new());
        }
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        Assert.Equal("StyledTable", component.SourceName);
        var table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(3, Assert.Single(table.Rows).Cells.Count);
        Assert.Equal("#0000FF", component.BorderColor, ignoreCase: true);
        Assert.Equal(1.5, component.BorderWidth);
        using SKBitmap bitmap = RenderComponent(component);
        double top = component.Bounds.Top, middle = top + component.Bounds.Height / 2;
        double firstCenter = component.Bounds.Left + component.Bounds.Width / 6;
        double secondCenter = component.Bounds.Left + component.Bounds.Width / 2;
        double thirdCenter = component.Bounds.Left + component.Bounds.Width * 5 / 6;
        Assert.True(IsRed(bitmap.GetPixel(Pixel(firstCenter), Pixel(top))));
        Assert.Equal(SKColors.White, bitmap.GetPixel(Pixel(component.Bounds.Left), Pixel(middle)));
        Assert.Equal(SKColors.White, bitmap.GetPixel(Pixel(secondCenter), Pixel(top)));
        SKColor inherited = bitmap.GetPixel(Pixel(thirdCenter), Pixel(top));
        Assert.True(inherited.Blue > 200 && inherited.Red < 50 && inherited.Green < 50);
    }

    /// <summary>合并单元格仅沿实际外轮廓描边，不在横向/纵向合并内部生成错误黑色接缝。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MergedCellsHaveNoInternalBorderSeam(bool vertical)
    {
        TableLayoutCell cell = new() { BorderLines = ReportBorderLines.All, BorderColor = "#FF0000", BorderWidth = 2,
            RowSpan = vertical ? 2 : 1, ColumnSpan = vertical ? 1 : 2 };
        TableLayoutContent table = new() { ColumnWidths = vertical ? [20] : [10, 10],
            Rows = vertical ? [new() { Height = 8, Cells = [cell] }, new() { Height = 8 }] : [new() { Height = 8, Cells = [cell] }] };
        using SKBitmap bitmap = RenderTable(table, vertical ? 16 : 8);
        Assert.Equal(SKColors.White, bitmap.GetPixel(Pixel(20), Pixel(vertical ? 18 : 14)));
        Assert.True(IsRed(bitmap.GetPixel(Pixel(10), Pixel(14))));
        Assert.True(IsRed(bitmap.GetPixel(Pixel(20), Pixel(vertical ? 26 : 18))));
    }

    private static SKBitmap Render(TableLayoutCell cell, string componentColor = "#000000", double componentWidth = 1)
        => RenderTable(new() { Rows = [new() { Height = 8, Cells = [cell] }] }, 8, componentColor, componentWidth);

    private static SKBitmap RenderTable(TableLayoutContent table, double height, string color = "#000000", double width = 1, ReportBorderLines lines = ReportBorderLines.None)
        => RenderComponent(new() { Bounds = new(10, 10, 20, height), Content = table,
            BorderLines = lines, BorderColor = color, BorderWidth = width });

    private static SKBitmap RenderComponent(LayoutComponent component)
    {
        SKBitmap bitmap = new(Pixel(component.Bounds.Right + 5), Pixel(component.Bounds.Bottom + 5));
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(SKColors.White);
        canvas.Scale(4);
        SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty);
        canvas.Flush();
        return bitmap;
    }

    private static int Pixel(double millimeters) => (int)Math.Round(millimeters * 72 / 25.4 * 4);
    private static bool IsRed(SKColor pixel) => pixel.Red > 200 && pixel.Green < 50 && pixel.Blue < 50;
}

using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Tables;

/// <summary>共享边线的真实图案、物理单位、相位和双线几何，不能只验证非空文件头。</summary>
public sealed class TableBorderGeometryTests
{
    /// <summary>SVG直接携带已缩放图案或独立双线，而不是四条连续实线。</summary>
    [Theory]
    [InlineData(ReportBorderStyle.Dash, "6 2")]
    [InlineData(ReportBorderStyle.Dot, "2 2")]
    [InlineData(ReportBorderStyle.DashDot, "6 2 2 2")]
    [InlineData(ReportBorderStyle.DashDotDot, "6 2 2 2 2 2")]
    [InlineData(ReportBorderStyle.Double, null)]
    public async Task SvgHasRealPatternsOrDoubleStrokes(ReportBorderStyle style, string? pattern)
    {
        var result = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = Layout(style) });
        var edges = XDocument.Parse(Encoding.UTF8.GetString(result.Content)).Descendants()
            .Where(node => (string?)node.Attribute("class") == "table-cell-border").ToArray();
        Assert.Equal(style == ReportBorderStyle.Double ? 8 : 4, edges.Length);
        foreach (var edge in edges)
        {
            Assert.Equal("2", (string?)edge.Attribute("stroke-width"));
            Assert.Equal(pattern, (string?)edge.Attribute("stroke-dasharray"));
        }
    }

    /// <summary>PNG和生产PDF绘制入口均有真实间隙/双线白心；不能以PDF头当作视觉验收。</summary>
    [Theory]
    [InlineData(ReportBorderStyle.Dash)] [InlineData(ReportBorderStyle.Dot)]
    [InlineData(ReportBorderStyle.DashDot)] [InlineData(ReportBorderStyle.DashDotDot)] [InlineData(ReportBorderStyle.Double)]
    public async Task PngAndPdfProductionHaveGaps(ReportBorderStyle style)
    {
        var layout = Layout(style);
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap image = SKBitmap.Decode(png.Content);
        AssertPattern(image, style);
        using SKBitmap pdfRaster = new(image.Width, image.Height);
        using SKCanvas canvas = new(pdfRaster); canvas.Clear(SKColors.White); canvas.Scale(96f / 72);
        SkiaPdfWriter.DrawComponent(canvas, layout.Pages[0].Bands[0].Components[0], SKPoint.Empty);
        canvas.Flush(); AssertPattern(pdfRaster, style);
        var pdf = await new PdfReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf.Content.AsSpan(0, 5)));
        // 仅显式验证运行写出证据；普通测试不产生持久文件，也不把这些文件发送到打印机。
        if (Environment.GetEnvironmentVariable("ARTSREPORT_BORDER_EVIDENCE") is string evidence && !string.IsNullOrWhiteSpace(evidence))
        {
            Directory.CreateDirectory(evidence);
            await File.WriteAllBytesAsync(Path.Combine(evidence, $"{style}.png"), png.Content);
            await File.WriteAllBytesAsync(Path.Combine(evidence, $"{style}.pdf"), pdf.Content);
        }
    }

    /// <summary>四种标准图案按最终线宽缩放，相位跟随页面位置，PDF/像素单位转换保持一致。</summary>
    [Theory]
    [InlineData(ReportBorderStyle.Dash, 2)] [InlineData(ReportBorderStyle.Dot, 2)]
    [InlineData(ReportBorderStyle.DashDot, 4)] [InlineData(ReportBorderStyle.DashDotDot, 6)]
    public void PhaseAndUnitsAreShared(ReportBorderStyle style, int segmentCount)
    {
        TableLayoutCell cell = new() { BorderStyle = style, BorderLines = ReportBorderLines.Top, BorderWidth = 2 };
        var bounds = new LayoutRectangle(-3, 7, 50, 20);
        var pixels = Assert.Single(TableBorderGeometry.Create(bounds, new(), cell, 96 / 25.4));
        var points = Assert.Single(TableBorderGeometry.Create(bounds, new(), cell, 72 / 25.4));
        Assert.Equal(segmentCount, pixels.DashPattern.Count);
        Assert.Equal(2, pixels.Width, 8); Assert.Equal(1.5, points.Width, 8);
        Assert.Equal(pixels.X1 * .75, points.X1, 8);
        Assert.Equal(pixels.DashOffset * .75, points.DashOffset, 8);
        Assert.InRange(pixels.DashOffset, 0, pixels.DashPattern.Sum());
        Assert.Equal(pixels.DashPattern.Select(value => value * .75), points.DashPattern);
    }

    /// <summary>双线生成八条独立笔画，四角按相邻有效线宽延伸/缩进，关闭的边不制造角缺口。</summary>
    [Fact]
    public void DoubleCornersAndSideOverridesAreIndependent()
    {
        TableLayoutCell cell = new() { BorderStyle = ReportBorderStyle.Double, BorderWidth = 2,
            BorderSides = new() { Top = new() { Width = 4 } } };
        var strokes = TableBorderGeometry.Create(new(10, 20, 40, 30), new(), cell, 96 / 25.4);
        Assert.Equal(8, strokes.Count);
        double x = 10 * 96 / 25.4, y = 20 * 96 / 25.4;
        Assert.Equal(x - 2, strokes[0].X1, 8); Assert.Equal(y - 4, strokes[0].Y1, 8);
        Assert.Equal(x + 2, strokes[1].X1, 8); Assert.Equal(y + 4, strokes[1].Y1, 8);
        cell.BorderLines = ReportBorderLines.Left;
        var leftOnly = TableBorderGeometry.Create(new(10, 20, 40, 30), new(), cell, 96 / 25.4);
        Assert.Equal(2, leftOnly.Count); Assert.Equal(y, leftOnly[0].Y1, 8);
        Assert.Equal(ReportBorderStyle.Double, cell.BorderStyle); Assert.Equal(4, cell.BorderSides.Top!.Width);
    }

    /// <summary>PNG堆叠页面的显示间隔不是物理页坐标，不能改变第二页垂直边线的图案相位。</summary>
    [Fact]
    public async Task PngPageStackingDoesNotShiftDashPhase()
    {
        var layout = Layout(ReportBorderStyle.DashDot); layout.Pages.Add(layout.Pages[0]);
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        int offset = (int)Math.Ceiling(50 * 96 / 25.4) + 12;
        int x = (int)Math.Ceiling(10 * 96 / 25.4), top = (int)Math.Ceiling(10 * 96 / 25.4);
        for (int y = top + 5; y < top + 65; y++) Assert.Equal(bitmap.GetPixel(x, y), bitmap.GetPixel(x, y + offset));
    }

    private static void AssertPattern(SKBitmap bitmap, ReportBorderStyle style)
    {
        int top = (int)Math.Round(10 * 96 / 25.4), left = (int)Math.Round(10 * 96 / 25.4), right = (int)Math.Round(60 * 96 / 25.4);
        bool Dark(int x, int y) => bitmap.GetPixel(x, y).Red < 100;
        if (style == ReportBorderStyle.Double)
        {
            int mid = (left + right) / 2;
            Assert.False(Dark(mid, top)); Assert.True(Dark(mid, top - 2)); Assert.True(Dark(mid, top + 2));
        }
        else
        {
            bool[] samples = Enumerable.Range(left + 8, right - left - 16).Select(x => Dark(x, top)).ToArray();
            Assert.Contains(true, samples); Assert.Contains(false, samples);
            Assert.True(samples.Zip(samples.Skip(1)).Count(pair => pair.First != pair.Second) > 10);
        }
    }

    private static ReportLayoutDocument Layout(ReportBorderStyle style) => new()
    {
        Pages = [new() { Width = 80, Height = 50, Bands = [new() { Components = [new()
        {
            Bounds = new(10, 10, 50, 20), Content = new TableLayoutContent
            { ColumnWidths = [50], Rows = [new() { Height = 20, Cells = [new() { BorderLines = ReportBorderLines.All, BorderStyle = style, BorderWidth = 2, Text = "" }] }] },
        }] }] }],
    };
}

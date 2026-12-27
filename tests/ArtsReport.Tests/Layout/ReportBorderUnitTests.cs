using ArtsReport.Tests.Export.Word;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.Layout;

/// <summary>验证普通报表边框像素到PDF磅、Word八分之一磅和DrawingML EMU的物理换算。</summary>
public sealed class ReportBorderUnitTests
{
    /// <summary>换算不修改模板数值，非法输入回退1像素，DrawingML合法范围独立钳制。</summary>
    [Theory]
    [InlineData(1, .75, 9525L)]
    [InlineData(2, 1.5, 19050L)]
    [InlineData(.5, .375, 4762L)]
    [InlineData(0, .75, 9525L)]
    [InlineData(-1, .75, 9525L)]
    [InlineData(double.NaN, .75, 9525L)]
    [InlineData(double.PositiveInfinity, .75, 9525L)]
    public void PixelsHaveStablePhysicalWidth(double pixels, double points, long emu)
    {
        Assert.Equal(points, ReportBorderWidthConverter.ToPoints(pixels));
        Assert.Equal(emu, DrawingMlTextBoxGeometry.GetBorderWidth(pixels));
    }

    /// <summary>DrawingML上下界不得把有限极端值写成非法EMU或Infinity。</summary>
    [Fact]
    public void DrawingWidthRemainsInsideSchemaLimits()
    {
        Assert.Equal(1, DrawingMlTextBoxGeometry.GetBorderWidth(double.Epsilon));
        Assert.Equal(20116800, DrawingMlTextBoxGeometry.GetBorderWidth(double.MaxValue));
    }

    /// <summary>PDF普通文本、表格和分格字格都按物理磅画框，不能遗漏逐字格入口。</summary>
    [Theory]
    [InlineData(0, 1, 6)] [InlineData(0, 2, 12)]
    [InlineData(1, 1, 6)] [InlineData(1, 2, 12)]
    [InlineData(2, 1, 6)] [InlineData(2, 2, 12)]
    public void PdfConsumersSharePixelWidth(int kind, double width, int expectedPixels)
    {
        object content = kind switch
        {
            1 => new TableLayoutContent { Rows = [new() { Height = 8, Cells = [new()] }] },
            2 => new TextLayoutContent { IsCellular = true, Cells = [new() { Bounds = new(0, 0, 20, 8) }] },
            _ => new TextLayoutContent(),
        };
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 8), Content = content,
            BorderLines = kind == 2 ? ReportBorderLines.None : ReportBorderLines.Top, BorderColor = "#FF0000", BorderWidth = width };
        using SKBitmap bitmap = new(800, 600);
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(SKColors.White);
        canvas.Scale(8);
        SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty);
        canvas.Flush();
        int center = (int)Math.Round(10 * 72 / 25.4 * 8);
        int x = (int)Math.Round(20 * 72 / 25.4 * 8);
        int count = Enumerable.Range(center - 20, 41).Count(y =>
        {
            SKColor pixel = bitmap.GetPixel(x, y);
            return pixel.Red > 200 && pixel.Green < 50 && pixel.Blue < 50;
        });
        Assert.InRange(count, expectedPixels - 1, expectedPixels + 1);
        Assert.Equal(width, component.BorderWidth);
    }

    /// <summary>Word逐字符格和普通表格都把2像素写成12个八分之一磅，保留原生可编辑内容。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WordCellConsumersUseEighthPoints(bool cellular)
    {
        object content = cellular
            ? new TextLayoutContent { IsCellular = true, Text = "A", Cells = [new() { Bounds = new(0, 0, 20, 8), Text = "A" }] }
            : new TableLayoutContent { Rows = [new() { Height = 8, Cells = [new() { Text = "A" }] }] };
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 8), Content = content, BorderColor = "#FF0000", BorderWidth = 2 };
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [component] }] }] };
        var output = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(output.Content);
        using MemoryStream stream = new(output.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry("word/document.xml")!.Open();
        XDocument document = XDocument.Load(xml);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XElement borders = Assert.Single(document.Descendants(w + "tcBorders"));
        Assert.All(borders.Elements(), border =>
        {
            Assert.Equal("12", (string?)border.Attribute(w + "sz"));
            Assert.Equal("FF0000", (string?)border.Attribute(w + "color"));
        });
        Assert.Equal("A", Assert.Single(document.Descendants(w + "t")).Value);
    }

    /// <summary>容器普通框按像素换算，但Shape专用笔画仍是磅，不能被重复换算。</summary>
    [Theory]
    [InlineData(false, "19050")]
    [InlineData(true, "25400")]
    public async Task WordContainerAndShapeKeepDifferentUnitContracts(bool shape, string expectedEmu)
    {
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 8), BorderLines = ReportBorderLines.All,
            BorderColor = "#FF0000", BorderWidth = 2,
            Content = shape ? new ShapeLayoutContent { StrokeColor = "#FF0000", StrokeWidth = 2 } : new ContainerLayoutContent() };
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [component] }] }] };
        var output = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(output.Content);
        using MemoryStream stream = new(output.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry("word/document.xml")!.Open();
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        Assert.Equal(expectedEmu, (string?)Assert.Single(XDocument.Load(xml).Descendants(a + "ln")).Attribute("w"));
    }
}

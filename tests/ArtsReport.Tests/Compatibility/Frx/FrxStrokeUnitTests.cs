using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>验证FRX像素笔画与内部Shape/Line磅笔画的双向换算，以及像素输出端的真实线宽。</summary>
public sealed class FrxStrokeUnitTests
{
    /// <summary>FRX Border.Width始终是像素，内部转换为磅，保存后恢复原像素且不重复换算。</summary>
    [Theory]
    [InlineData(false, 1, .75)] [InlineData(false, 2, 1.5)] [InlineData(false, 4, 3)]
    [InlineData(true, 1, .75)] [InlineData(true, 2, 1.5)] [InlineData(true, 4, 3)]
    public async Task FrxPixelWidthRoundTripsThroughPointModel(bool line, double pixels, double points)
    {
        string kind = line ? "LineObject" : "ShapeObject";
        string xml = $"<Report><ReportPage Name=\"Page1\"><ReportTitleBand Name=\"Title1\" Height=\"37.8\"><{kind} Name=\"Stroke1\" Width=\"75.6\" Height=\"30.24\" Border.Color=\"#FF0000\" Border.Width=\"{pixels.ToString(CultureInfo.InvariantCulture)}\" Diagonal=\"false\" DashPattern=\"2, 1\" /></ReportTitleBand></ReportPage></Report>";
        FrxReportTemplateSerializer serializer = new();
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportDocument report = await serializer.ReadAsync(input, new());
        ReportComponent component = Assert.Single(Assert.Single(report.Pages[0].Bands).Components);
        Assert.Equal(points, StrokeWidth(component));
        using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        XElement element = Assert.Single(XDocument.Load(saved).Descendants(kind));
        Assert.Equal(pixels, double.Parse((string)element.Attribute("Border.Width")!, CultureInfo.InvariantCulture));
        saved.Position = 0;
        ReportDocument reopened = await serializer.ReadAsync(saved, new());
        Assert.Equal(points, StrokeWidth(reopened.Pages[0].Bands[0].Components[0]));
        if (line) Assert.Equal(new[] { 2d, 1d }, Assert.IsType<LineObject>(component).DashPattern);
    }

    /// <summary>专用磅线宽包含多位小数时，连续保存重开不能被通用五位小数格式逐次量化。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedStrokeSaveDoesNotQuantizePointWidth(bool line)
    {
        const double points = 1.234567891234;
        ReportComponent component = line ? new LineObject { StrokeWidth = points } : new ShapeObject { StrokeWidth = points };
        component.Name = "PreciseStroke";
        component.Width = 20;
        component.Height = 8;
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Height = 10, Components = [component] }] }] };
        FrxReportTemplateSerializer serializer = new();
        for (int iteration = 0; iteration < 8; iteration++)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
            Assert.Equal(points, StrokeWidth(report.Pages[0].Bands[0].Components[0]), precision: 12);
        }
    }

    /// <summary>内部3磅笔画在PNG/SVG/HTML像素空间应为4像素，虚线和线帽使用同一实际像素宽度。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PixelOutputsConvertPointStrokeAndRelativeDecoration(bool line)
    {
        object content = line
            ? new LineLayoutContent { Color = "#FF0000", StrokeWidth = 3, Diagonal = false, DashPattern = [2, 1], StartCap = new() { Style = LineCapStyle.Circle, Width = 2, Height = 2 } }
            : new ShapeLayoutContent { StrokeColor = "#FF0000", StrokeWidth = 3, Kind = ShapeKind.Rectangle };
        LayoutComponent component = new() { Bounds = new(10, 10, 20, 8), ComponentKind = line ? "LineObject" : "ShapeObject", Content = content };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 50, Height = 40, Bands = [new() { Components = [component] }] }] };
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XDocument document = XDocument.Parse(Encoding.UTF8.GetString(svg.Content));
        XElement stroke = document.Descendants().First(element => element.Name.LocalName == (line ? "line" : "rect") && (string?)element.Attribute("stroke") == "#FF0000");
        Assert.Equal("4", (string?)stroke.Attribute("stroke-width"));
        if (line)
        {
            Assert.Equal("8 4", (string?)stroke.Attribute("stroke-dasharray"));
            XElement cap = Assert.Single(document.Descendants().Where(element => element.Name.LocalName == "ellipse"));
            Assert.Equal("4", (string?)cap.Attribute("rx"));
            Assert.Equal("4", (string?)cap.Attribute("ry"));
        }
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("stroke-width=\"4\"", html, StringComparison.Ordinal);
        // 位图宽度测量用实线，虚线节奏已由SVG独立检查，避免采样位置恰落在空隙。
        if (content is LineLayoutContent lineContent) { lineContent.DashPattern = []; lineContent.StartCap.Style = LineCapStyle.None; }
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        int x = Pixel(20), center = Pixel(10);
        int count = Enumerable.Range(center - 8, 17).Count(y => { SKColor pixel = bitmap.GetPixel(x, y); return pixel.Red > 200 && pixel.Green < 50 && pixel.Blue < 50; });
        Assert.InRange(count, 3, 5);
    }

    private static double StrokeWidth(ReportComponent component) => component switch
    { LineObject line => line.StrokeWidth, ShapeObject shape => shape.StrokeWidth, _ => throw new InvalidOperationException("样本不是笔画组件。") };
    private static int Pixel(double millimeters) => (int)Math.Ceiling(millimeters / 25.4 * 96);
}

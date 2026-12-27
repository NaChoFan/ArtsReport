using ArtsReport.Tests.Export.Word;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Rendering;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Common;
using ArtsReport.Export.Word;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Pdf;
using SkiaSharp;

namespace ArtsReport.Tests.Tables;

/// <summary>显式单格毫米留白的模板、内容区域、实际输出及未覆盖格式诊断。</summary>
public sealed class TableCellPaddingTests
{
    /// <summary>四边原生单位只换算一次，三格式保存；SVG/HTML/DOCX使用相同毫米值，不叠加隐式偏移。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task PaddingRoundTripsAndReachesOutputs(TemplateFormat format)
    {
        const string xml = "<Report><ReportPage><ReportTitleBand Height='151.2'><TableObject Width='151.2' Height='151.2'><TableRow Height='151.2'><TableCell Text='HH' Padding='3.78,7.56,11.34,15.12'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var source = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]).Rows[0].Cells[0];
        Assert.Equal(1, source.Padding!.Left, 8); Assert.Equal(2, source.Padding.Top, 8); Assert.Equal(3, source.Padding.Right, 8); Assert.Equal(4, source.Padding.Bottom, 8);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        var cell = Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Cells[0]; Assert.NotSame(source.Padding, cell.Padding);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("padding:2mm 3mm 4mm 1mm;", html);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout }); XNamespace s = "http://www.w3.org/2000/svg";
        var span = Assert.Single(XDocument.Parse(Encoding.UTF8.GetString(svg.Content)).Descendants(s + "tspan"));
        Assert.InRange(double.Parse(span.Attribute("x")!.Value, CultureInfo.InvariantCulture), (component.Bounds.Left + 1) * 96 / 25.4 - .01, (component.Bounds.Left + 1) * 96 / 25.4 + .01);
        Assert.InRange(double.Parse(span.Attribute("y")!.Value, CultureInfo.InvariantCulture), (component.Bounds.Top + 2) * 96 / 25.4 - .01, (component.Bounds.Top + 2) * 96 / 25.4 + .01);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(word.Content);
        using ZipArchive package = new(new MemoryStream(word.Content)); using var doc = package.GetEntry("word/document.xml")!.Open(); XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var margins = Assert.Single(XDocument.Load(doc).Descendants(w + "tcMar"));
        Assert.Equal(Math.Round(2 * 1440 / 25.4).ToString(CultureInfo.InvariantCulture), margins.Element(w + "top")!.Attribute(w + "w")!.Value);
        await Assert.ThrowsAsync<ReportRenderingException>(() => new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }));
    }

    /// <summary>非对称留白在PDF和PNG实际墨迹中移动相同毫米距离，显式零值不叠加旧默认留白。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ExplicitPaddingMovesInkInMillimeters(bool png)
    {
        var origin = await Ink(new()); var padded = await Ink(new() { Left = 5, Top = 2 }); double scale = (png ? 96 : 72) / 25.4;
        Assert.InRange(padded.X - origin.X, 5 * scale - 2, 5 * scale + 2);
        Assert.InRange(padded.Y - origin.Y, 2 * scale - 2, 2 * scale + 2);
        async Task<(int X, int Y)> Ink(ReportPadding padding)
        {
            LayoutComponent component = new() { Bounds = new(3, 3, 40, 30), FontFamily = "Arial", FontSize = 14, Foreground = "#000000", BorderLines = ReportBorderLines.None,
                Content = new TableLayoutContent { ColumnWidths = [40], Rows = [new() { Height = 30, Cells = [new() { Text = "HH", WordWrap = false, Padding = padding, ColumnSpan = 1, RowSpan = 1, BorderLines = ReportBorderLines.None }] }] } };
            using SKBitmap bitmap = png ? SKBitmap.Decode((await new PngReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 50, Height = 45, Bands = [new() { Components = [component] }] }] } })).Content) : new SKBitmap(220, 180);
            if (!png) { using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White); SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty); canvas.Flush(); }
            List<(int X, int Y)> ink = [];
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++) if (bitmap.GetPixel(x, y).Red < 128) ink.Add((x, y));
            Assert.NotEmpty(ink); return (ink.Min(point => point.X), ink.Min(point => point.Y));
        }
    }

    /// <summary>坏数值与溢出不能进入几何；过大但有限留白将内容区域收敛到零，而不越出外轮廓。</summary>
    [Theory]
    [InlineData(-1d)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void InvalidPaddingIsRejected(double value) => Assert.Throws<ReportLayoutException>(() => ReportPaddingGeometry.Copy(new() { Left = value }));

    /// <summary>零内容区域、源副本隔离以及双边总和溢出边界。</summary>
    [Fact]
    public void ContentBoundsClampAndCopyDoesNotAlias()
    {
        ReportPadding source = new() { Left = 20, Top = 30 }; var copy = ReportPaddingGeometry.Copy(source)!; copy.Left = 0; Assert.Equal(20, source.Left);
        var bounds = ReportPaddingGeometry.ContentBounds(new(0, 0, 10, 10), source, 1); Assert.Equal(new LayoutRectangle(10, 10, 0, 0), bounds);
        Assert.Throws<ReportLayoutException>(() => ReportPaddingGeometry.Copy(new() { Left = double.MaxValue, Right = double.MaxValue }));
    }

    /// <summary>原生显式坏Padding不能套用图片容错并静默转换为零。</summary>
    [Theory]
    [InlineData("1,2,3")] [InlineData("1,-2,3,4")] [InlineData("NaN,2,3,4")]
    public async Task InvalidNativePaddingIsNotSilentlyNormalized(string value)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes($"<Report><ReportPage><ReportTitleBand><TableObject><TableRow><TableCell Padding='{value}'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>"));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
    }
}

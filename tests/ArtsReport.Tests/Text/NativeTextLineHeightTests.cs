using System.Text;
using System.Xml.Linq;
using System.IO.Compression;
using SkiaSharp;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;
using ArtsReport.Export.Excel;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Text;

/// <summary>原生LineHeight为绝对像素，不能当字号倍率；结构回归不冒充商业版像素认证。</summary>
public sealed class NativeTextLineHeightTests
{
    /// <summary>普通字体、继承样式及内联字体改变均不能让原生固定行高随字号放大。</summary>
    [Theory]
    [InlineData("", "Arial, 12pt")]
    [InlineData("Style='Large'", "")]
    [InlineData("Style='Large'", "Arial, 18pt")]
    public async Task NativePixelsRenderAsFixedMillimeters(string style, string font)
    {
        string xml = $"<Report><Styles><Style Name='Large' Font='Arial, 20pt'/></Styles><ReportPage><ReportTitleBand Height='100'><TextObject Name='T' Width='200' Height='100' Text='one&#10;two' LineHeight='16' {style} {(font.Length == 0 ? "" : "Font='" + font + "'")}/></ReportTitleBand></ReportPage></Report>";
        var report = await ReadAsync(xml); var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("line-height:4.233mm;", html); Assert.DoesNotContain("line-height:16;", html);
    }

    /// <summary>产品倍率写成原生像素，内联字号和命名样式均参与计算，不能把1.5倍率直接写成1.5像素。</summary>
    [Theory]
    [InlineData(false, 12, 24)]
    [InlineData(true, 20, 40)]
    public async Task ProductMultiplierWritesPhysicalNativePixels(bool named, double size, double expected)
    {
        TextObject text = new() { Name = "T", Text = "one\ntwo", Width = 80, Height = 30, LineHeight = 1.5,
            FontSize = named ? null : size, StyleName = named ? "Large" : null };
        ReportDocument report = new() { Styles = [new() { Name = "Large", FontSize = size }], Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 40, Components = [text] }] }] };
        using MemoryStream output = new(); await new FrxReportTemplateSerializer().WriteAsync(report, output, new()); output.Position = 0;
        var root = XDocument.Load(output); var node = Assert.Single(root.Descendants("TextObject"));
        Assert.Equal(expected, double.Parse(node.Attribute("LineHeight")!.Value, System.Globalization.CultureInfo.InvariantCulture), 8);
    }

    /// <summary>三种模板保存绝对毫米与备用倍率，清除固定行高后仍可恢复原倍率，不让FRX量化扩展值。</summary>
    [Fact]
    public async Task ThreeFormatsPreserveBothPhysicalAndRelativeValues()
    {
        const double fixedHeight = 4.233333333333333, ratio = 1.23456789;
        foreach (IReportTemplateSerializer serializer in new IReportTemplateSerializer[] { new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer() })
        {
            ReportDocument original = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Components = [new TextObject { FixedLineHeight = fixedHeight, LineHeight = ratio }] }] }] };
            using MemoryStream stream = new(); await serializer.WriteAsync(original, stream, new()); stream.Position = 0;
            var loaded = await serializer.ReadAsync(stream, new()); var text = Assert.IsType<TextObject>(loaded.Pages[0].Bands[0].Components[0]);
            Assert.Equal(fixedHeight, text.FixedLineHeight); Assert.Equal(ratio, text.LineHeight);
        }
    }

    /// <summary>固定毫米参与CanGrow，字号/样式改变不能改变三行所需高度。</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public async Task FixedHeightControlsAutoGrowIndependentOfFont(double size)
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 2,
            Components = [new TextObject { Name = "T", Text = "HH\nHH\nHH", FontSize = size, Width = 80, Height = 2, CanGrow = true, FixedLineHeight = 8, LineHeight = 99 }] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(24, layout.Pages[0].Bands[0].Components[0].Bounds.Height, 8);
    }

    /// <summary>PDF实际生产绘制与PNG实际导出均检查三行墨迹，固定距离不被字号、倍率、对齐或字体度量覆盖。</summary>
    [Theory]
    [InlineData(false, 12, TextVerticalAlignment.Top)]
    [InlineData(false, 20, TextVerticalAlignment.Center)]
    [InlineData(false, 20, TextVerticalAlignment.Bottom)]
    [InlineData(true, 12, TextVerticalAlignment.Top)]
    [InlineData(true, 20, TextVerticalAlignment.Center)]
    [InlineData(true, 20, TextVerticalAlignment.Bottom)]
    public async Task FixedPhysicalRowsMoveRealInk(bool png, double size, TextVerticalAlignment alignment)
    {
        LayoutComponent component = Component(size, alignment); const int scale = 4;
        SKBitmap bitmap;
        double advance;
        if (png)
        {
            bitmap = SKBitmap.Decode((await new PngReportExporter().RenderAsync(Context(component))).Content);
            advance = LayoutUnitConverter.MillimetersToPixels(8);
        }
        else
        {
            bitmap = new(800, 1000); using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White); canvas.Scale(scale);
            SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty); canvas.Flush(); advance = LayoutUnitConverter.MillimetersToPoints(8) * scale;
        }
        using (bitmap)
        {
            List<int> starts = []; bool previous = false;
            for (int y = 0; y < bitmap.Height; y++)
            {
                bool ink = false;
                for (int x = 0; x < bitmap.Width && !ink; x++) { SKColor pixel = bitmap.GetPixel(x, y); ink = pixel.Red < 128 && pixel.Green < 128 && pixel.Blue < 128; }
                if (ink && !previous) starts.Add(y); previous = ink;
            }
            Assert.Equal(3, starts.Count); Assert.InRange(starts[1] - starts[0], advance - 1.5, advance + 1.5); Assert.InRange(starts[2] - starts[1], advance - 1.5, advance + 1.5);
        }
    }

    /// <summary>固定行高进入Word精确twip、Excel绘图百分磅；不能只改HTML而遗留Office实际行距。</summary>
    [Fact]
    public async Task OfficeOutputsPreserveExactPhysicalSpacing()
    {
        RenderContext context = Context(Component(20, TextVerticalAlignment.Top));
        using (ZipArchive docx = new(new MemoryStream((await new DocxReportExporter().RenderAsync(context)).Content)))
        {
            XDocument xml = XDocument.Load(docx.GetEntry("word/document.xml")!.Open()); XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            Assert.Contains(xml.Descendants(w + "spacing"), element => (string?)element.Attribute(w + "line") == "454" && (string?)element.Attribute(w + "lineRule") == "exact");
        }
        using (ZipArchive xlsx = new(new MemoryStream((await new XlsxReportExporter().RenderAsync(context)).Content)))
        {
            var entry = xlsx.GetEntry("xl/drawings/drawing1.xml"); Assert.NotNull(entry); XDocument xml = XDocument.Load(entry.Open());
            XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
            var spacing = xml.Descendants(a + "lnSpc").Select(element => (string?)element.Element(a + "spcPts")?.Attribute("val")).ToArray();
            Assert.Equal(3, spacing.Length); Assert.All(spacing, value => Assert.Equal("2268", value));
        }
    }

    /// <summary>FPX通过正式加载管线复用同一毫米解码，读取后改单页字号不改变已准备行距。</summary>
    [Fact]
    public async Task FpxKeepsNativePhysicalSpacingAfterFontEdit()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><TextObject Text='HH&#10;HH' Width='200' Height='100' LineHeight='16' Font='Arial, 12pt'/></DataBand></ReportPage></pages></preparedreport>"));
        using ArtsReport.Integration.Report report = new(); await report.LoadPreparedAsync(stream);
        var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; component.FontSize = 30;
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.Contains("line-height:4.233mm;", html); Assert.Equal(16 / 96d * 25.4, Assert.IsType<TextLayoutContent>(component.Content).FixedLineHeight, 8);
    }

    /// <summary>未应用字体的命名样式不能参与倍率的原生像素换算。</summary>
    [Fact]
    public async Task DisabledStyleFontDoesNotChangeNativeSpacing()
    {
        ReportDocument report = new() { Styles = [new() { Name = "Large", FontSize = 30, ApplyFont = false }],
            Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Components = [new TextObject { StyleName = "Large", LineHeight = 1.5 }] }] }] };
        using MemoryStream stream = new(); await new FrxReportTemplateSerializer().WriteAsync(report, stream, new()); stream.Position = 0;
        Assert.Equal("20", Assert.Single(XDocument.Load(stream).Descendants("TextObject")).Attribute("LineHeight")!.Value);
    }

    /// <summary>显式坏值不能被单位转换或产品扩展变成零行高；输入必须非负有限。</summary>
    [Theory]
    [InlineData("LineHeight='NaN'")]
    [InlineData("LineHeight='Infinity'")]
    [InlineData("LineHeight='-1'")]
    [InlineData("ArtsReport.LineHeightRatio='NaN'")]
    [InlineData("ArtsReport.FixedLineHeight='-1'")]
    [InlineData("ArtsReport.FixedLineHeight='Infinity'")]
    public async Task InvalidNativeOrExtensionSpacingRejectsInsteadOfFallingBack(string property)
    {
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync("<Report><ReportPage><ReportTitleBand><TextObject " + property + "/></ReportTitleBand></ReportPage></Report>"));
    }

    /// <summary>有限原值在单位乘法中仍可能溢出；写出前拒绝，不能把Infinity文件交付调用方。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhysicalUnitOverflowRejectsBeforeWritingStream(bool fixedHeight)
    {
        TextObject text = new() { LineHeight = fixedHeight ? 0 : double.MaxValue, FixedLineHeight = fixedHeight ? double.MaxValue : 0 };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Components = [text] }] }] };
        using MemoryStream stream = new();
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().WriteAsync(report, stream, new()));
        Assert.Equal(0, stream.Length);
    }

    /// <summary>跨页切片同时保留固定行高和备用倍率，六行顺序不丢不重；不同字号不改变物理切点。</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(18)]
    public async Task PageSlicesRetainPhysicalSpacingAndEveryLine(double size)
    {
        string sample = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-band-can-break.frx");
        using FileStream input = File.OpenRead(sample); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var source = Assert.IsType<TextObject>(report.Pages[0].Bands.Single(band => band.Name == "BreakData").Components.Single(component => component.Name == "BodyText"));
        source.FixedLineHeight = 4; source.LineHeight = 99; source.FontSize = size;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var parts = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(component => component.SourceName == "BodyText")
            .Select(component => Assert.IsType<TextLayoutContent>(component.Content)).ToArray();
        Assert.Equal(2, parts.Length); Assert.All(parts, part => { Assert.Equal(4, part.FixedLineHeight); Assert.Equal(99, part.LineHeight); });
        Assert.Equal(source.Text.Split('\n'), parts.SelectMany(part => part.Text.Split('\n')).ToArray());
    }

    private static LayoutComponent Component(double size, TextVerticalAlignment alignment) => new() { ComponentKind = "TextObject", Bounds = new(10, 10, 50, 60), FontFamily = "Arial", FontSize = size,
        Foreground = "#000000", Content = new TextLayoutContent { Text = "HHH\nHHH\nHHH", FixedLineHeight = 8, LineHeight = 99, WordWrap = false, VerticalAlignment = alignment, UseFontMetricsLineHeight = true } };
    private static RenderContext Context(LayoutComponent component) => new() { LayoutDocument = new() { Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components = [component] }] }] } };

    private static async Task<ReportDocument> ReadAsync(string xml)
    { using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); return await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions()); }
}

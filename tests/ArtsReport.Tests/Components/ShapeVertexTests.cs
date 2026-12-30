using ArtsReport.Tests.Barcodes;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.Components;

/// <summary>覆盖原生折线、多边形的坐标、顶点冻结、输出路径和模板边界。</summary>
public sealed class ShapeVertexTests
{
    private static readonly string Sample = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "custom-vertices.frx");

    /// <summary>原生纯色限定在几何轮廓内；折线保持开口，边界上的闭合多边形描边不能被双重裁剪。</summary>
    /// <returns>对 FRX 读写后的 HTML 预览执行几何和颜色断言。</returns>
    [Fact]
    public async Task NativeFillColorStaysInsideShapeAndPreservesEdgeStrokes()
    {
        const string xml = """
            <Report><ReportPage Name="P"><ReportTitleBand Name="Title" Height="170">
              <PolygonObject Name="Panel" Fill.Color="Orange" Width="100" Height="80"
                  PolyPoints="0\0\0|0\-80\1|100\-80\1|100\0\1" CenterX="0" CenterY="80"/>
              <ShapeObject Name="Mark" Shape="Diamond" Width="28" Height="28" Fill.Color="MediumSeaGreen" Border.Color="White"/>
              <PolyLineObject Name="Line" Fill.Color="Orange" Width="100" Height="80"
                  PolyPoints="0\0\0|0\80\1|100\80\1" CenterX="0" CenterY="0"/>
            </ReportTitleBand></ReportPage></Report>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var shapes = reopened.Pages[0].Bands[0].Components.OfType<ShapeObject>().ToArray();
        Assert.Equal(new string?[] { "#ffa500", "#3cb371", null }, shapes.Select(shape => shape.FillColor));
        Assert.All(shapes, shape => Assert.Null(shape.Background));
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new());
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("polygon points='0,100 0,0 100,0 100,100' fill=\"#ffa500\"", html);
        Assert.Contains("polygon points='50,1 99,50 50,99 1,50' fill=\"#3cb371\"", html);
        Assert.DoesNotContain("background-color:#3cb371", html);
        Assert.Contains(".report-component.shape-object,.shape-object>svg{overflow:visible}", html);
    }

    /// <summary>小尺寸视口边界点须跟随 FRX 的三位小数舍入，重开时仍然位于右下角。</summary>
    [Fact]
    public async Task RoundedViewportRetainsBoundaryPoints()
    {
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        using FileStream input = File.OpenRead(Sample);
        ReportDocument document = await service.LoadAsync(input, Sample);
        ShapeObject line = Assert.IsType<ShapeObject>(document.Pages[0].Bands[0].Components[0]);
        line.Width = line.Height = 1.0001;
        line.Points[^1] = new ShapePoint { X = 100, Y = 100 };
        using MemoryStream stream = new();
        await service.SaveAsync(stream, "small.frx", document);
        stream.Position = 0;
        ReportDocument saved = await service.LoadAsync(stream, "small.frx");
        ShapePoint last = Assert.IsType<ShapeObject>(saved.Pages[0].Bands[0].Components[0]).Points[^1];
        Assert.Equal(100, last.X, 8);
        Assert.Equal(100, last.Y, 8);
    }

    /// <summary>新建多边形按轮廓顺时针布点，切换至基础形状再切回来时保留用户编辑。</summary>
    [Fact]
    public void DesignerStartsWithSimplePolygonAndKeepsEdits()
    {
        ShapeObject shape = new();
        PropertyInspector.SetShapeKind(shape, ShapeKind.Polygon);
        Assert.Equal("50,5 95,40 80,95 20,95 5,40", ShapeGeometry.ToSvgPoints(shape.Points));
        shape.Points[0].X = 40;
        PropertyInspector.SetShapeKind(shape, ShapeKind.Rectangle);
        PropertyInspector.SetShapeKind(shape, ShapeKind.Polygon);
        Assert.Equal(40, shape.Points[0].X);
    }

    /// <summary>FRX 中心偏移与负坐标按视口归一化，模板往返和自有 FPX 不得丢失顶点。</summary>
    [Fact]
    public async Task VerticesRoundTripAndFreeze()
    {
        ReportTemplateService service = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using FileStream input = File.OpenRead(Sample);
        ReportDocument document = await service.LoadAsync(input, Sample);
        foreach (string filename in new[] { "paths.frx", "paths.artsreport.xml", "paths.artsreport.json" })
        {
            using MemoryStream output = new();
            await service.SaveAsync(output, filename, document);
            output.Position = 0;
            ReportDocument saved = await service.LoadAsync(output, filename);
            ShapeObject line = Assert.IsType<ShapeObject>(saved.Pages[0].Bands[0].Components[0]);
            ShapeObject arrow = Assert.IsType<ShapeObject>(saved.Pages[0].Bands[0].Components[1]);
            Assert.Equal(ShapeKind.Polyline, line.Kind);
            Assert.Equal(ShapeKind.Polygon, arrow.Kind);
            Assert.Equal("10,80 30,30 50,50 75,10 90,80", ShapeGeometry.ToSvgPoints(line.Points));
            Assert.Equal(7, arrow.Points.Count);
            Assert.Equal(90, arrow.Points[3].X, 8);
        }
        using Report report = new();
        await report.LoadAsync(Sample);
        await report.PrepareAsync();
        Assert.IsType<ShapeObject>(report.Document.Pages[0].Bands[0].Components[0]).Points[0].X = 70;
        using MemoryStream snapshot = new();
        await report.SavePreparedAsync(snapshot);
        snapshot.Position = 0;
        using Report reopened = new();
        await reopened.LoadPreparedAsync(snapshot);
        var components = reopened.PreparedPages!.Pages[0].Bands[0].Components;
        ShapeLayoutContent path = Assert.IsType<ShapeLayoutContent>(components[0].Content);
        Assert.Equal(10, path.Points[0].X, 8);
        Assert.Equal(ShapeKind.Polyline, path.Kind);
        Assert.Null(path.FillColor);
        Assert.Equal(7, Assert.IsType<ShapeLayoutContent>(components[1].Content).Points.Count);
    }

    /// <summary>实际 HTML 和独立 SVG 均保留开闭属性，PDF 和 PNG 也能直接导出。</summary>
    [Fact]
    public async Task ExportsRealPaths()
    {
        using Report report = new();
        await report.LoadAsync(Sample);
        await report.PrepareAsync();
        RenderContext context = new() { LayoutDocument = report.PreparedPages! };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("polyline points='10,80 30,30 50,50 75,10 90,80'", html);
        Assert.Contains("polygon points='10,30 60,30 60,10 90,50 60,90 60,70 10,70'", html);
        XDocument svg = XDocument.Parse(Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content).TrimStart('\uFEFF'));
        Assert.Equal(5, Assert.Single(svg.Descendants(), e => e.Name.LocalName == "polyline").Attribute("points")!.Value.Split(' ').Length);
        Assert.Equal(7, Assert.Single(svg.Descendants(), e => e.Name.LocalName == "polygon").Attribute("points")!.Value.Split(' ').Length);
        Assert.True((await new PdfReportExporter().RenderAsync(context)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(context)).Content.Length > 500);
    }

    /// <summary>检查 Office 内部 XML，折线不可闭合，多边形不可降级为预设矩形。</summary>
    /// <param name="format">含原生矢量绘图的输出格式。</param>
    /// <param name="part">实际保存几何的文档部件。</param>
    [Theory]
    [InlineData(RenderFormat.Docx, "word/document.xml")]
    [InlineData(RenderFormat.Xlsx, "xl/drawings/drawing1.xml")]
    [InlineData(RenderFormat.Ods, "content.xml")]
    public async Task OfficeKeepsEditablePaths(RenderFormat format, string part)
    {
        using Report report = new();
        await report.LoadAsync(Sample);
        using ZipArchive archive = new(new MemoryStream((await report.RenderAsync(format)).Content), ZipArchiveMode.Read);
        using Stream stream = archive.GetEntry(part)!.Open();
        XDocument drawing = XDocument.Load(stream);
        if (format == RenderFormat.Ods)
        {
            Assert.Single(drawing.Descendants(), e => e.Name.LocalName == "polyline");
            Assert.Single(drawing.Descendants(), e => e.Name.LocalName == "polygon");
            return;
        }
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement[] paths = drawing.Descendants(a + "custGeom").ToArray();
        Assert.Equal(new[] { 5, 7 }, paths.Select(path => path.Descendants(a + "pt").Count()));
        Assert.Empty(paths[0].Descendants(a + "close"));
        Assert.Single(paths[1].Descendants(a + "close"));
    }

    /// <summary>通过生产绘制入口逐点验证折线不闭合、不填色，多边形首尾连接并填充，外部区域留白。</summary>
    /// <param name="pdf">真时采用 PDF 的磅坐标路径，假时实际编码 PNG 并回读。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkiaPathsPreserveClosureAndFill(bool pdf)
    {
        double scale = (pdf ? 72 : 96) / 25.4;
        foreach (ShapeKind kind in new[] { ShapeKind.Polyline, ShapeKind.Polygon })
        {
            ShapeObject shape = new()
            {
                Kind = kind, StrokeColor = "#000000", FillColor = "#FF0000", StrokeWidth = 4,
                Points = [new() { X = 10, Y = 80 }, new() { X = 50, Y = 10 }, new() { X = 90, Y = 80 }]
            };
            LayoutComponent component = new()
            {
                ComponentKind = nameof(ShapeObject), Bounds = new(0, 0, 200 / scale, 100 / scale),
                Content = ReportPrimitiveContentFactory.CreateShape(shape)
            };
            using SKBitmap image = await BarcodeRasterTests.Raster(component, pdf, 200, 100, scale);
            Assert.Equal(SKColors.White, image.GetPixel(10, 10));
            Assert.Equal(SKColors.Black, image.GetPixel(60, 45));
            Assert.Equal(kind == ShapeKind.Polygon ? SKColors.Red : SKColors.White, image.GetPixel(100, 50));
            Assert.Equal(kind == ShapeKind.Polygon ? SKColors.Black : SKColors.White, image.GetPixel(100, 80));
        }
    }

    /// <summary>多边形闭合段应用末点出柄和首点入柄，开放折线单侧缺省用弦长三分之一补齐。</summary>
    /// <returns>校验原视口下曲线中点、直线锚点及 FRX 重开的任务。</returns>
    [Fact]
    public async Task NativeCurveHandlesRespectViewportAndClosingEdge()
    {
        const string xml = """
            <Report><ReportPage><ReportTitleBand Width="700" Height="200">
              <PolygonObject Name="Closed" Width="100" Height="100" CenterX="50" CenterY="50"
                  PolyPoints_v2="-50/-50/L/0/100|0/-25|50/-50/R/0/100"/>
              <PolyLineObject Name="Open" Width="100" Height="100" PolyPoints_v2="0/0/R/0/80|100/0"/>
            </ReportTitleBand></ReportPage></Report>
            """;
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var document = await serializer.ReadAsync(source, options);
        using var saved = new MemoryStream();
        await serializer.WriteAsync(document, saved, new ReportSaveOptions());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, options);
        foreach (var report in new[] { document, reopened })
        {
            var objects = report.Pages[0].Bands[0].Components;
            var closed = Assert.IsType<ShapeObject>(objects[0]);
            Assert.Equal(0, closed.Points[0].X);
            Assert.Equal(25, closed.Points[1].Y, 5);
            Assert.Equal(100, closed.Points[2].X);
            Assert.Equal(75, closed.Points.Max(point => point.Y), 5);
            var open = Assert.IsType<ShapeObject>(objects[1]);
            var midpoint = open.Points[open.Points.Count / 2];
            Assert.Equal(37.5, midpoint.X, 5);
            Assert.Equal(30, midpoint.Y, 5);
            Assert.Equal(100, open.Points[^1].X);
        }
    }

    /// <summary>损坏的控制柄、非有限或越界坐标不能静默转换为直线或默认矩形。</summary>
    /// <param name="points">不属于支持范围的原生点串。</param>
    [Theory]
    [InlineData("0/0|10/20/R/1|30/10")]
    [InlineData("0/0|10/20/X/1/2|30/10")]
    [InlineData("0/0|10/20/L/1/2/L/2/1|30/10")]
    [InlineData("0/0|10/20/R/1/NaN|30/10")]
    [InlineData("0/0|10/20/R/1/1e200|30/10")]
    [InlineData("0/0|NaN/10|10/5")]
    [InlineData("0/0|50/5|10/5")]
    [InlineData("0/0|10/5")]
    public async Task RejectsMalformedPolygon(string points)
    {
        string xml = $"<Report><ReportPage><ReportTitleBand><PolygonObject Name='P' Width='40' Height='30' PolyPoints_v2='{points}' /></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => service.LoadAsync(input, "shape.frx"));
        Assert.Contains("FRX_SHAPE_POINTS_INVALID", error.ToString());
    }
}

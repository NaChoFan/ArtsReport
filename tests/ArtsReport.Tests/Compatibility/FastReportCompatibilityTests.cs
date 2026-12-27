using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Serialization;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Compatibility;

/// <summary>
/// 包含 FRX 兼容测试。
/// </summary>
public sealed class FastReportCompatibilityTests
{
    /// <summary>验证真实 FRX ReportInfo 作者、说明、关键字和创建程序可导入并无损写回。</summary>
    [Fact]
    public async Task FrxReportInfoMetadataRoundTrips()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "report-info-metadata.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        Assert.Equal("年度销售报告", report.Name);
        Assert.Equal("FunnyArts 团队", report.Author);
        Assert.Equal("PDF 元数据与归档输出回归", report.Description);
        Assert.Equal("销售,年度,归档", report.Keywords);
        Assert.Equal("FastReport .NET", report.Creator);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XElement root = XDocument.Load(output).Root!;
        Assert.Equal(report.Author, root.Attribute("ReportInfo.Author")?.Value);
        Assert.Equal(report.Description, root.Attribute("ReportInfo.Description")?.Value);
        Assert.Equal(report.Keywords, root.Attribute("ReportInfo.Keywords")?.Value);
        Assert.Equal(report.Creator, root.Attribute("ReportInfo.CreatorVersion")?.Value);
    }
    /// <summary>验证 ShapeObject 五种商业几何名称、视觉输出和 Office 原生 Drawing 可无损往返。</summary>
    [Fact]
    public async Task FrxShapeKindsRenderAndRoundTrip()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-shape-object.frx");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(report.Pages[0].Bands);
        Assert.Equal(ShapeKind.RoundedRectangle, Assert.IsType<ShapeObject>(band.Components.Single(component => component.Name == "RoundCard")).Kind);
        Assert.Equal(ShapeKind.Triangle, Assert.IsType<ShapeObject>(band.Components.Single(component => component.Name == "TriangleBadge")).Kind);
        Assert.Equal(ShapeKind.Diamond, Assert.IsType<ShapeObject>(band.Components.Single(component => component.Name == "DiamondBadge")).Kind);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        RenderContext context = new() { LayoutDocument = layout };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("polygon points='50,1 99,99 1,99'", html, StringComparison.Ordinal);
        Assert.Contains("polygon points='50,1 99,50 50,99 1,50'", html, StringComparison.Ordinal);
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content);
        Assert.Equal(2, svg.Split("<polygon", StringSplitOptions.None).Length - 1);
        Assert.True((await new PdfReportExporter().RenderAsync(context)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(context)).Content.Length > 500);

        using (ZipArchive docx = new(new MemoryStream((await new DocxReportExporter().RenderAsync(context)).Content), ZipArchiveMode.Read))
        {
            XDocument document = XDocument.Load(docx.GetEntry("word/document.xml")!.Open());
            XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
            string[] geometries = document.Descendants(drawing + "prstGeom").Select(element => element.Attribute("prst")?.Value ?? string.Empty).ToArray();
            Assert.Contains("roundRect", geometries); Assert.Contains("triangle", geometries); Assert.Contains("diamond", geometries); Assert.Contains("ellipse", geometries);
        }
        using (ZipArchive xlsx = new(new MemoryStream((await new XlsxReportExporter().RenderAsync(context)).Content), ZipArchiveMode.Read))
        {
            XDocument drawingDocument = XDocument.Load(xlsx.GetEntry("xl/drawings/drawing1.xml")!.Open());
            XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
            string[] geometries = drawingDocument.Descendants(drawing + "prstGeom").Select(element => element.Attribute("prst")?.Value ?? string.Empty).ToArray();
            Assert.Contains("roundRect", geometries); Assert.Contains("triangle", geometries); Assert.Contains("diamond", geometries); Assert.Contains("ellipse", geometries);
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string frx = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("Shape=\"RoundRectangle\"", frx, StringComparison.Ordinal);
        Assert.DoesNotContain("Shape=\"RoundedRectangle\"", frx, StringComparison.Ordinal);
        ReportDocument roundTrip = await serializer.ReadAsync(new MemoryStream(output.ToArray()), new ReportLoadOptions());
        Assert.Equal(ShapeKind.Diamond, Assert.IsType<ShapeObject>(roundTrip.Pages[0].Bands[0].Components.Single(component => component.Name == "DiamondBadge")).Kind);
    }

    /// <summary>验证 PictureObject 旋转、透明、灰度、平铺和内边距可从真实 FRX 进入全部高保真输出。</summary>
    [Fact]
    public async Task FrxPictureEffectsRenderAndRoundTrip()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-picture-effects.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        PictureObject picture = Assert.IsType<PictureObject>(report.Pages[0].Bands[0].Components.Single(component => component.Name == "EffectPicture"));
        Assert.Equal(PictureSizeMode.Contain, picture.SizeMode);
        Assert.Equal(PictureImageAlign.Bottom_Right, picture.ImageAlign);
        Assert.Equal(PictureShape.Ellipse, picture.Shape);
        Assert.Equal("#ffffff", picture.TransparentColor);
        Assert.Equal(45, picture.Angle);
        Assert.True(picture.Grayscale);
        Assert.Equal(.25, picture.Transparency, precision: 5);
        Assert.Equal(2, picture.Padding.Left, precision: 5);
        Assert.Equal(1, picture.Padding.Top, precision: 5);
        Assert.Equal(3, picture.Padding.Right, precision: 5);
        Assert.Equal(4, picture.Padding.Bottom, precision: 5);
        PictureObject tiled = Assert.IsType<PictureObject>(report.Pages[0].Bands[0].Components.Single(component => component.Name == "TiledPicture"));
        Assert.True(tiled.Tile);
        Assert.Equal(PictureSizeMode.Stretch, tiled.SizeMode);
        PictureObject expressionPicture = Assert.IsType<PictureObject>(report.Pages[0].Bands[0].Components.Single(component => component.Name == "ExpressionPicture"));
        Assert.Equal("[PhotoBytes]", expressionPicture.ImageSourceExpression);
        Assert.True(expressionPicture.ShowErrorImage);
        Assert.Equal(30, expressionPicture.MaxWidth, precision: 5);
        Assert.Equal(20, expressionPicture.MaxHeight, precision: 5);
        Assert.Equal(30, expressionPicture.Width, precision: 5);
        Assert.Equal(20, expressionPicture.Height, precision: 5);

        byte[] pixelBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        ReportLayoutDocument expressionLayout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            EvaluateExpression = (expression, _) => expression == "[PhotoBytes]" ? pixelBytes : null,
        });
        PictureLayoutContent expressionContent = Assert.IsType<PictureLayoutContent>(expressionLayout.Pages[0].Bands[0].Components.Single(component => component.SourceName == "ExpressionPicture").Content);
        Assert.StartsWith("data:image/png;base64,", expressionContent.Source, StringComparison.Ordinal);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        PictureLayoutContent content = Assert.IsType<PictureLayoutContent>(layout.Pages[0].Bands[0].Components.Single(component => component.SourceName == "EffectPicture").Content);
        Assert.Equal(45, content.Angle);
        Assert.Equal(.25, content.Transparency, precision: 5);
        RenderContext context = new() { LayoutDocument = layout };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("transform:rotate(45deg)", html, StringComparison.Ordinal);
        Assert.Contains("filter:grayscale(1)", html, StringComparison.Ordinal);
        Assert.Contains("opacity:0.75", html, StringComparison.Ordinal);
        Assert.Contains("object-position:right bottom", html, StringComparison.Ordinal);
        Assert.Contains("clip-path:ellipse(50% 50% at 50% 50%)", html, StringComparison.Ordinal);
        Assert.Contains("▧ [PhotoBytes]", html, StringComparison.Ordinal);
        Assert.Contains("background-repeat:repeat", html, StringComparison.Ordinal);
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content);
        Assert.Contains("rotate(45", svg, StringComparison.Ordinal);
        Assert.Contains("opacity=\"0.75\"", svg, StringComparison.Ordinal);
        Assert.Contains("preserveAspectRatio=\"xMaxYMax meet\"", svg, StringComparison.Ordinal);
        Assert.Contains("<clipPath", svg, StringComparison.Ordinal);
        Assert.Contains("<ellipse", svg, StringComparison.Ordinal);
        Assert.Contains("<pattern", svg, StringComparison.Ordinal);
        Assert.True((await new PdfReportExporter().RenderAsync(context)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(context)).Content.Length > 500);

        RenderResult docx = await new DocxReportExporter().RenderAsync(context);
        using (ZipArchive package = new(new MemoryStream(docx.Content), ZipArchiveMode.Read))
        {
            XDocument document = XDocument.Load(package.GetEntry("word/document.xml")!.Open());
            XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
            Assert.Contains(document.Descendants(drawing + "xfrm"), element => element.Attribute("rot")?.Value == "2700000");
            Assert.NotEmpty(document.Descendants(drawing + "grayscl"));
            Assert.Contains(document.Descendants(drawing + "alphaModFix"), element => element.Attribute("amt")?.Value == "75000");
            Assert.NotEmpty(document.Descendants(drawing + "tile"));
            Assert.Contains(document.Descendants(drawing + "prstGeom"), element => element.Attribute("prst")?.Value == "ellipse");
        }

        RenderResult xlsx = await new XlsxReportExporter().RenderAsync(context);
        using (ZipArchive package = new(new MemoryStream(xlsx.Content), ZipArchiveMode.Read))
        {
            XDocument drawingDocument = XDocument.Load(package.GetEntry("xl/drawings/drawing1.xml")!.Open());
            XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
            Assert.Contains(drawingDocument.Descendants(drawing + "xfrm"), element => element.Attribute("rot")?.Value == "2700000");
            Assert.NotEmpty(drawingDocument.Descendants(drawing + "grayscl"));
            Assert.Contains(drawingDocument.Descendants(drawing + "alphaModFix"), element => element.Attribute("amt")?.Value == "75000");
            Assert.NotEmpty(drawingDocument.Descendants(drawing + "tile"));
            Assert.Contains(drawingDocument.Descendants(drawing + "prstGeom"), element => element.Attribute("prst")?.Value == "ellipse");
        }

        await using MemoryStream output = new();
        tiled.SizeMode = PictureSizeMode.Cover;
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string frx = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("Angle=\"45\"", frx, StringComparison.Ordinal);
        Assert.Contains("Transparency=\"0.25\"", frx, StringComparison.Ordinal);
        Assert.Contains("Padding=\"7.56, 3.78, 11.34, 15.12\"", frx, StringComparison.Ordinal);
        Assert.Contains("ArtsReport.SizeMode=\"Cover\"", frx, StringComparison.Ordinal);
        Assert.Contains("ImageSourceExpression=", frx, StringComparison.Ordinal);
        Assert.Contains("ImageAlign=\"Bottom_Right\"", frx, StringComparison.Ordinal);
        Assert.Contains("Shape=\"Ellipse\"", frx, StringComparison.Ordinal);
        Assert.Contains("TransparentColor=\"#ffffff\"", frx, StringComparison.Ordinal);
        Assert.Contains("ShowErrorImage=\"true\"", frx, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MaxWidth=\"113.4\"", frx, StringComparison.Ordinal);
        output.Position = 0;
        PictureObject roundTrip = Assert.IsType<PictureObject>((await serializer.ReadAsync(output, new ReportLoadOptions())).Pages[0].Bands[0].Components[0]);
        Assert.True(roundTrip.Grayscale);
        Assert.Equal(PictureImageAlign.Bottom_Right, roundTrip.ImageAlign);
        Assert.Equal(PictureShape.Ellipse, roundTrip.Shape);
        Assert.Equal("#ffffff", roundTrip.TransparentColor);
        Assert.Equal(4, roundTrip.Padding.Bottom, precision: 5);
        PictureObject roundTripTiled = Assert.IsType<PictureObject>((await serializer.ReadAsync(new MemoryStream(output.ToArray()), new ReportLoadOptions())).Pages[0].Bands[0].Components[1]);
        Assert.Equal(PictureSizeMode.Cover, roundTripTiled.SizeMode);
        PictureObject roundTripExpression = Assert.IsType<PictureObject>((await serializer.ReadAsync(new MemoryStream(output.ToArray()), new ReportLoadOptions())).Pages[0].Bands[0].Components[2]);
        Assert.Equal("[PhotoBytes]", roundTripExpression.ImageSourceExpression);
        Assert.True(roundTripExpression.ShowErrorImage);
        Assert.Equal(30, roundTripExpression.MaxWidth, precision: 5);
    }

    /// <summary>验证商业版 LineObject 的对角线、线帽和自定义虚线可双向保留并统一渲染。</summary>
    [Fact]
    public async Task FrxLineCapsDashAndDirectionRenderAndRoundTrip()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-line-caps.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(report.Pages[0].Bands);

        LineObject arrow = Assert.IsType<LineObject>(band.Components.Single(component => component.Name == "ArrowDash"));
        Assert.True(arrow.Diagonal);
        Assert.Equal(LineCapStyle.Circle, arrow.StartCap.Style);
        Assert.Equal(LineCapStyle.Arrow, arrow.EndCap.Style);
        Assert.Equal([6d, 3d, 2d, 3d], arrow.DashPattern);
        LineObject horizontal = Assert.IsType<LineObject>(band.Components.Single(component => component.Name == "HorizontalLine"));
        Assert.False(horizontal.Diagonal);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LineLayoutContent arrowLayout = Assert.IsType<LineLayoutContent>(layout.Pages[0].Bands[0].Components.Single(component => component.SourceName == "ArrowDash").Content);
        Assert.Equal((0d, 0d, 1d, 1d), LineDrawingGeometry.GetEndpoints(arrowLayout, 60, 15));
        LineLayoutContent horizontalLayout = Assert.IsType<LineLayoutContent>(layout.Pages[0].Bands[0].Components.Single(component => component.SourceName == "HorizontalLine").Content);
        Assert.Equal((0d, 0d, 1d, 0d), LineDrawingGeometry.GetEndpoints(horizontalLayout, 60, 5));

        RenderContext context = new() { LayoutDocument = layout };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("stroke-dasharray=\"12 6 4 6\"", html, StringComparison.Ordinal);
        Assert.Contains("line-cap arrow", html, StringComparison.Ordinal);
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content);
        Assert.Contains("line-cap circle", svg, StringComparison.Ordinal);
        Assert.Contains("line-cap diamond", svg, StringComparison.Ordinal);
        Assert.True((await new PdfReportExporter().RenderAsync(context)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(context)).Content.Length > 500);

        RenderResult docx = await new DocxReportExporter().RenderAsync(context);
        using (ZipArchive package = new(new MemoryStream(docx.Content), ZipArchiveMode.Read))
        {
            XDocument document = XDocument.Load(package.GetEntry("word/document.xml")!.Open());
            XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
            Assert.NotEmpty(document.Descendants(drawing + "custDash"));
            Assert.Contains(document.Descendants(drawing + "headEnd"), element => element.Attribute("type")?.Value == "oval");
            Assert.Contains(document.Descendants(drawing + "tailEnd"), element => element.Attribute("type")?.Value == "triangle");
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string frx = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("DashPattern=\"6, 3, 2, 3\"", frx, StringComparison.Ordinal);
        Assert.Contains("StartCap.Style=\"Circle\"", frx, StringComparison.Ordinal);
        Assert.Contains("EndCap.Style=\"Arrow\"", frx, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTrip = await serializer.ReadAsync(output, new ReportLoadOptions());
        LineObject roundTripArrow = Assert.IsType<LineObject>(roundTrip.Pages[0].Bands[0].Components.Single(component => component.Name == "ArrowDash"));
        Assert.Equal(LineCapStyle.Arrow, roundTripArrow.EndCap.Style);
        Assert.Equal([6d, 3d, 2d, 3d], roundTripArrow.DashPattern);
    }

    /// <summary>验证商业版 CheckBoxObject 符号、线宽、隐藏和编辑元数据可双向保留并统一渲染。</summary>
    [Fact]
    public async Task FrxCheckBoxSymbolsRenderAndRoundTrip()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-checkbox-symbols.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(report.Pages[0].Bands);

        CheckBoxObject cross = Assert.IsType<CheckBoxObject>(band.Components.Single(component => component.Name == "CheckedCross"));
        Assert.True(cross.IsChecked);
        Assert.Equal(CheckBoxCheckedSymbol.Cross, cross.CheckedSymbol);
        Assert.Equal(CheckBoxUncheckedSymbol.None, cross.UncheckedSymbol);
        Assert.Equal(1.6, cross.CheckWidthRatio, precision: 5);
        Assert.True(cross.Editable);
        CheckBoxObject minus = Assert.IsType<CheckBoxObject>(band.Components.Single(component => component.Name == "UncheckedMinus"));
        Assert.False(minus.IsChecked);
        Assert.Equal(CheckBoxUncheckedSymbol.Minus, minus.UncheckedSymbol);
        Assert.Equal(2, minus.CheckWidthRatio, precision: 5);
        CheckBoxObject hidden = Assert.IsType<CheckBoxObject>(band.Components.Single(component => component.Name == "HiddenUnchecked"));
        Assert.True(hidden.HideIfUnchecked);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutBand layoutBand = Assert.Single(Assert.Single(layout.Pages).Bands);
        CheckBoxLayoutContent crossContent = Assert.IsType<CheckBoxLayoutContent>(layoutBand.Components.Single(component => component.SourceName == "CheckedCross").Content);
        Assert.Equal("☒", CheckBoxSymbolFormatter.GetSymbol(crossContent));
        Assert.Equal(2, CheckBoxSymbolGeometry.GetLines(crossContent).Count);
        CheckBoxLayoutContent fillContent = Assert.IsType<CheckBoxLayoutContent>(layoutBand.Components.Single(component => component.SourceName == "CheckedFill").Content);
        Assert.True(CheckBoxSymbolGeometry.IsFilled(fillContent));
        CheckBoxLayoutContent minusContent = Assert.IsType<CheckBoxLayoutContent>(layoutBand.Components.Single(component => component.SourceName == "UncheckedMinus").Content);
        Assert.Equal("⊟", CheckBoxSymbolFormatter.GetSymbol(minusContent));
        Assert.Single(CheckBoxSymbolGeometry.GetLines(minusContent));
        Assert.False(layoutBand.Components.Single(component => component.SourceName == "HiddenUnchecked").IsVisible);

        RenderContext renderContext = new() { LayoutDocument = layout };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(renderContext)).Content);
        Assert.Contains("☒", html, StringComparison.Ordinal);
        Assert.Contains("⊟", html, StringComparison.Ordinal);
        Assert.DoesNotContain("未选中隐藏", html, StringComparison.Ordinal);
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(renderContext)).Content);
        Assert.Contains("stroke-width=\"2.24\"", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#0969da\"", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("未选中隐藏", svg, StringComparison.Ordinal);
        Assert.True((await new PdfReportExporter().RenderAsync(renderContext)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(renderContext)).Content.Length > 500);

        RenderResult xlsx = await new XlsxReportExporter().RenderAsync(renderContext);
        using (ZipArchive workbook = new(new MemoryStream(xlsx.Content), ZipArchiveMode.Read))
        using (StreamReader worksheetReader = new(workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open()))
        {
            string worksheet = await worksheetReader.ReadToEndAsync();
            Assert.Contains("☒ 交叉选中", worksheet, StringComparison.Ordinal);
            Assert.Contains("⊟ 减号未选中", worksheet, StringComparison.Ordinal);
            Assert.DoesNotContain("未选中隐藏", worksheet, StringComparison.Ordinal);
        }

        RenderResult docx = await new DocxReportExporter().RenderAsync(renderContext);
        using (ZipArchive wordPackage = new(new MemoryStream(docx.Content), ZipArchiveMode.Read))
        {
            XDocument wordDocument = XDocument.Load(wordPackage.GetEntry("word/document.xml")!.Open());
            XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            string wordText = string.Concat(wordDocument.Descendants(word + "t").Select(item => item.Value));
            Assert.Contains("☒ 交叉选中", wordText, StringComparison.Ordinal);
            Assert.Contains("⊟ 减号未选中", wordText, StringComparison.Ordinal);
            Assert.DoesNotContain("未选中隐藏", wordText, StringComparison.Ordinal);
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string frx = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("CheckedSymbol=\"Cross\"", frx, StringComparison.Ordinal);
        Assert.Contains("UncheckedSymbol=\"Minus\"", frx, StringComparison.Ordinal);
        Assert.Contains("CheckWidthRatio=\"1.6\"", frx, StringComparison.Ordinal);
        Assert.Contains("HideIfUnchecked=\"true\"", frx, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Editable=\"true\"", frx, StringComparison.OrdinalIgnoreCase);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        CheckBoxObject roundTripCross = Assert.IsType<CheckBoxObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "CheckedCross"));
        Assert.Equal(CheckBoxCheckedSymbol.Cross, roundTripCross.CheckedSymbol);
        Assert.Equal(1.6, roundTripCross.CheckWidthRatio, precision: 5);
        Assert.True(roundTripCross.Editable);
    }

    /// <summary>
    /// 验证基础 FRX 模板可以导入为统一报表模型。
    /// </summary>
    [Fact]
    public async Task FrxTemplateCanImportBasicObjects()
    {
        const string frx = """
            <?xml version="1.0" encoding="utf-8"?>
            <Report>
              <ReportPage Name="Page1" PaperWidth="210" PaperHeight="297">
                <DataBand Name="Data1" Height="75.6">
                  <TextObject Name="Text1" Left="37.8" Top="18.9" Width="151.2" Height="18.9" Text="Hello" />
                </DataBand>
              </ReportPage>
            </Report>
            """;

        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(frx));
        ReportDocument report = await new FrxReportTemplateSerializer().ReadAsync(stream, new ReportLoadOptions());

        ReportBand band = Assert.Single(report.Pages[0].Bands);
        TextObject text = Assert.IsType<TextObject>(Assert.Single(band.Components));
        Assert.Equal("Hello", text.Text);
        Assert.Equal(10, text.Left, precision: 2);
    }

    /// <summary>
    /// 验证常见 FRX 数据源、样式、Band 属性、表达式和高级组件可以导入。
    /// </summary>
    [Fact]
    public async Task FrxTemplateImportsCommonProductionFeatures()
    {
        const string frx = """
            <?xml version="1.0" encoding="utf-8"?>
            <Report ReportInfo.Name="FRX生产模板">
              <Dictionary>
                <MsSqlDataConnection Name="MainDb" ConnectionString="Server=.;Database=Sales" ConnectionStringExpression="[Parameters.Db]" />
                <TableDataSource Name="Orders" Alias="订单" ReferenceName="OrdersTable" Connection="MainDb" TableName="dbo.Orders" SelectCommand="select * from Orders">
                  <Column Name="Amount" Alias="金额" DataType="System.Decimal" />
                </TableDataSource>
              </Dictionary>
              <Styles>
                <Style Name="Header" Font="Microsoft YaHei, 12pt, style=Bold" TextFill="SolidFill [Blue]" Fill="SolidFill [Yellow]" Border.Lines="Left, Bottom" Border.Color="#00008b" Border.Width="1.5" ApplyFill="false" />
              </Styles>
              <ReportPage Name="Page1" PaperWidth="297" PaperHeight="210" Landscape="true">
                <GroupHeaderBand Name="Group1" Height="37.8" Condition="[Orders.Category]" KeepTogether="true" RepeatOnEveryPage="true" StartNewPage="true">
                  <TextObject Name="NameText" Width="151.2" Height="18.9" Text="[Orders.Name]" HorzAlign="Center" Format.Format="#,##0.00" VertAlign="Bottom" CanGrow="true" Style="Header" Font="SimSun, 11pt, style=Bold|Italic" TextFill="Solid [Red]" Fill="Solid [Yellow]" Border.Lines="Left, Top, Bottom" Border.Color="Blue" Border.Width="2" />
                  <PictureObject Name="Photo" Left="151.2" Width="75.6" Height="75.6" DataColumn="[Orders.Photo]" Stretch="true" />
                  <BarcodeObject Name="Qr" Top="18.9" Width="75.6" Height="75.6" Text="[Orders.Code]" Barcode="QRCode" ShowText="false" />
                  <MSChartObject Name="SalesChart" Left="226.8" Width="151.2" Height="75.6" Title="销售" ChartType="Line" DataSource="Orders" CategoryExpression="[Orders.Month]" ValueExpression="[Orders.Amount]" />
                  <MatrixObject Name="SalesMatrix" Top="94.5" Width="302.4" Height="151.2" DataSource="Orders" AggregateFunction="Avg">
                    <MatrixRow Expression="[Orders.Region]" />
                    <MatrixColumn Expression="[Orders.Month]" />
                    <MatrixCell Expression="[Orders.Amount]" />
                  </MatrixObject>
                </GroupHeaderBand>
              </ReportPage>
            </Report>
            """;

        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(frx));
        ReportDocument report = await new FrxReportTemplateSerializer().ReadAsync(stream, new ReportLoadOptions());

        Assert.Equal("FRX生产模板", report.Name);
        ReportDataConnection connection = Assert.Single(report.DataConnections);
        Assert.Equal("MainDb", connection.Name);
        Assert.Equal("MsSqlDataConnection", connection.Provider);
        Assert.Equal("Server=.;Database=Sales", connection.ConnectionString);
        Assert.Equal("[Parameters.Db]", connection.ConnectionStringExpression);
        ReportDataSource source = Assert.Single(report.DataSources);
        Assert.Equal("Orders", source.Name);
        Assert.Equal("订单", source.Alias);
        Assert.True(source.Enabled);
        Assert.Equal("OrdersTable", source.ReferenceName);
        Assert.Equal(ReportDataSourceKind.Sql, source.Kind);
        Assert.Equal("select * from Orders", source.Query);
        Assert.Equal("MainDb", source.ConnectionName);
        Assert.Equal("dbo.Orders", source.TableName);
        ReportDataField field = Assert.Single(source.Fields);
        Assert.Equal("Amount", field.Name);
        Assert.Equal("金额", field.DisplayName);
        Assert.Equal("Decimal", field.DataType);
        ReportStyle style = Assert.Single(report.Styles);
        Assert.Equal("Microsoft YaHei", style.FontFamily);
        Assert.Equal(12, style.FontSize);
        Assert.True(style.Bold);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, style.BorderLines);
        Assert.Equal("#00008b", style.BorderColor);
        Assert.Equal(1.5, style.BorderWidth);
        Assert.False(style.ApplyFill);
        Assert.True(style.ApplyFont);
        Assert.True(style.ApplyBorder);
        Assert.Equal(PageOrientation.Landscape, report.Pages[0].Settings.Orientation);

        ReportBand band = Assert.Single(report.Pages[0].Bands);
        Assert.Equal("[Fields.Category]", band.GroupExpression);
        Assert.True(band.KeepTogether);
        Assert.True(band.RepeatOnEveryPage);
        Assert.True(band.StartNewPage);
        TextObject textObject = Assert.IsType<TextObject>(band.Components.Single(component => component.Name == "NameText"));
        Assert.Equal("[Fields.Name]", textObject.Expression);
        Assert.Equal(TextHorizontalAlignment.Center, textObject.HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Bottom, textObject.VerticalAlignment);
        Assert.True(textObject.CanGrow);
        Assert.Equal("#,##0.00", textObject.FormatString);
        Assert.Equal("Header", textObject.StyleName);
        Assert.Equal("SimSun", textObject.FontFamily);
        Assert.Equal(11, textObject.FontSize);
        Assert.True(textObject.Bold);
        Assert.True(textObject.Italic);
        Assert.Equal("#ff0000", textObject.Foreground);
        Assert.Equal("#ffff00", textObject.Background);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Top | ReportBorderLines.Bottom, textObject.BorderLines);
        Assert.Equal("#0000ff", textObject.BorderColor);
        Assert.Equal(2, textObject.BorderWidth);
        PictureObject picture = Assert.IsType<PictureObject>(band.Components.Single(component => component.Name == "Photo"));
        Assert.Equal(PictureSourceKind.DataField, picture.SourceKind);
        Assert.Equal(PictureSizeMode.Stretch, picture.SizeMode);
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(band.Components.Single(component => component.Name == "Qr"));
        Assert.Equal(BarcodeKind.QrCode, barcode.Kind);
        Assert.Equal("[Fields.Code]", barcode.Expression);
        Assert.False(barcode.ShowText);
        ChartObject chart = Assert.IsType<ChartObject>(band.Components.Single(component => component.Name == "SalesChart"));
        Assert.Equal(ChartKind.Line, chart.Kind);
        Assert.Equal("[Fields.Amount]", chart.ValueExpression);
        MatrixObject matrix = Assert.IsType<MatrixObject>(band.Components.Single(component => component.Name == "SalesMatrix"));
        Assert.Equal(MatrixAggregateKind.Average, matrix.AggregateKind);
        Assert.Equal("[Fields.Region]", matrix.RowExpression);
        Assert.Equal("[Fields.Month]", matrix.ColumnExpression);
    }

    /// <summary>验证统一模型写出 FRX 后再读取，常用生产属性不会丢失。</summary>
    [Fact]
    public async Task FrxTemplateCanRoundTripCommonProductionObjects()
    {
        ReportDocument source = new()
        {
            Name = "往返报表", ScriptCode = "// FRX 脚本占位",
            DataConnections = [new ReportDataConnection { Name = "MainDb", Provider = "SQLiteDataConnection", ConnectionString = "Data Source=orders.db", ConnectionStringExpression = "[Parameters.Connection]" }],
            DataSources = [new ReportDataSource { Name = "Orders", Kind = ReportDataSourceKind.Sql, Source = "Main", Query = "select * from Orders", ConnectionName = "MainDb", TableName = "Orders" }],
            Styles = [new ReportStyle { Name = "Header", FontFamily = "Microsoft YaHei", FontSize = 12, Foreground = "#112233", Background = "#eeeeee", Bold = true, Italic = true, BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom, BorderColor = "#224466", BorderWidth = 2, ApplyFill = false }],
            Pages = [new ReportPage
            {
                Name = "Page1", Settings = new PageSettings { Width = 297, Height = 210, Orientation = PageOrientation.Landscape },
                Bands = [new ReportBand
                {
                    Name = "Data1", Kind = ReportBandKind.Data, Height = 30, DataSourceName = "Orders", FilterExpression = "[Fields.Amount] > 0", KeepTogether = true,
                    Components =
                    [
                        new TextObject { Name = "NameText", Left = 10, Top = 2, Width = 40, Height = 8, Expression = "[Fields.Name]", IsVisible = false, IsLocked = true, StyleName = "Header", HorizontalAlignment = TextHorizontalAlignment.Center, FontFamily = "SimSun", FontSize = 11, Foreground = "#123456", Background = "#f0f0f0", Bold = false, Italic = true, WordWrap = false, Angle = 45, Trimming = TextTrimming.EllipsisWord, AutoShrink = TextAutoShrinkMode.FontSize, AutoShrinkMinSize = 7, LineHeight = 1.4, BorderLines = ReportBorderLines.All, BorderColor = "#654321", BorderWidth = 1.5 },
                        new PictureObject { Name = "Photo", Left = 52, Width = 20, Height = 20, Source = "[Fields.Photo]", SourceKind = PictureSourceKind.DataField, SizeMode = PictureSizeMode.Stretch },
                        new TableObject { Name = "Table1", Left = 75, Width = 60, Height = 20, RepeatHeader = true, Columns = [new TableColumn { Name = "LabelColumn", Width = 20 }, new TableColumn { Name = "ValueColumn", Width = 40 }], Rows = [new TableRow { Height = 8, Cells = [new TableCell { Expression = "[Fields.Name]", ColumnSpan = 2, RowSpan = 2, FontFamily = "Microsoft YaHei", FontSize = 14, Foreground = "#112233", Background = "#ddeeff", Bold = true, Italic = true, FormatString = "#,##0.00", HorizontalAlignment = TextHorizontalAlignment.Right, VerticalAlignment = TextVerticalAlignment.Bottom, BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom, BorderColor = "#336699", BorderWidth = 2 }] }] },
                        new BarcodeObject { Name = "Qr", Left = 140, Width = 25, Height = 20, Expression = "[Fields.Code]", Kind = BarcodeKind.QrCode, ShowText = false },
                        new ChartObject { Name = "Chart1", Left = 170, Width = 50, Height = 25, Title = "销售", Kind = ChartKind.Line, DataSourceName = "Orders", CategoryExpression = "[Fields.Month]", ValueExpression = "[Fields.Amount]" },
                        new MatrixObject { Name = "Matrix1", Left = 225, Width = 60, Height = 25, DataSourceName = "Orders", RowExpression = "[Fields.Region]", ColumnExpression = "[Fields.Month]", ValueExpression = "[Fields.Amount]", AggregateKind = MatrixAggregateKind.Average, CornerText = "区域", NullDimensionText = "未分类", EmptyCellText = "-", TotalText = "总计", RowDimensions = [new MatrixDimensionDefinition { Expression = "[Fields.Region]", Title = "区域", SortDirection = ReportSortDirection.Ascending }, new MatrixDimensionDefinition { Expression = "[Fields.City]", Title = "城市", SortDirection = ReportSortDirection.Descending }], ColumnDimensions = [new MatrixDimensionDefinition { Expression = "[Fields.Year]", Title = "年度" }, new MatrixDimensionDefinition { Expression = "[Fields.Month]", Title = "月份", SortDirection = ReportSortDirection.Ascending }], CellStyleRules = [new MatrixCellStyleRule { Name = "高值", MinimumValue = 100, Target = MatrixCellStyleTarget.All, Foreground = "#B42318", Background = "#FEE2E2", FontSize = 12, Bold = true }] },
                    ],
                }],
            }],
        };

        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream stream = new();
        await serializer.WriteAsync(source, stream, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("SQLiteDataConnection", xml);
        using (MemoryStream xmlStream = new(stream.ToArray()))
        {
            XElement connectionElement = Assert.Single(XDocument.Load(xmlStream).Descendants("SQLiteDataConnection"));
            Assert.Single(connectionElement.Elements("TableDataSource"));
        }
        Assert.Contains("TableName=\"Orders\"", xml);
        Assert.Contains("TableDataSource", xml);
        Assert.Contains("MatrixObject", xml);
        Assert.Contains("ColSpan=\"2\"", xml);
        Assert.Contains("Visible=\"false\"", xml);
        Assert.Contains("Restrictions=\"DontMove, DontResize, DontDelete\"", xml);
        Assert.Contains("Border.Lines=\"Left, Bottom\"", xml);
        Assert.Contains("ApplyFill=\"false\"", xml, StringComparison.OrdinalIgnoreCase);

        stream.Position = 0;
        ReportDocument result = await serializer.ReadAsync(stream, new ReportLoadOptions());
        Assert.Equal(source.Name, result.Name);
        Assert.Equal(source.ScriptCode, result.ScriptCode);
        ReportDataConnection roundTrippedConnection = Assert.Single(result.DataConnections);
        Assert.Equal("SQLiteDataConnection", roundTrippedConnection.Provider);
        Assert.Equal("Data Source=orders.db", roundTrippedConnection.ConnectionString);
        Assert.Equal("[Parameters.Connection]", roundTrippedConnection.ConnectionStringExpression);
        Assert.Equal("MainDb", result.DataSources[0].ConnectionName);
        Assert.Equal("Orders", result.DataSources[0].TableName);
        ReportStyle roundTrippedStyle = Assert.Single(result.Styles);
        Assert.True(roundTrippedStyle.Bold);
        Assert.True(roundTrippedStyle.Italic);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, roundTrippedStyle.BorderLines);
        Assert.Equal("#224466", roundTrippedStyle.BorderColor);
        Assert.Equal(2, roundTrippedStyle.BorderWidth);
        Assert.False(roundTrippedStyle.ApplyFill);
        Assert.True(roundTrippedStyle.ApplyBorder);
        Assert.Equal(PageOrientation.Landscape, result.Pages[0].Settings.Orientation);
        ReportBand band = Assert.Single(result.Pages[0].Bands);
        Assert.Equal(30, band.Height, precision: 2);
        Assert.Equal("Orders", band.DataSourceName);
        Assert.Equal(6, band.Components.Count);
        TextObject roundTrippedText = Assert.IsType<TextObject>(band.Components[0]);
        Assert.Equal("[Fields.Name]", roundTrippedText.Expression);
        Assert.False(roundTrippedText.IsVisible);
        Assert.True(roundTrippedText.IsLocked);
        Assert.Equal("SimSun", roundTrippedText.FontFamily);
        Assert.Equal(11, roundTrippedText.FontSize);
        Assert.Equal("#123456", roundTrippedText.Foreground);
        Assert.Equal("#f0f0f0", roundTrippedText.Background);
        Assert.False(roundTrippedText.Bold);
        Assert.True(roundTrippedText.Italic);
        Assert.False(roundTrippedText.WordWrap);
        Assert.Equal(45, roundTrippedText.Angle);
        Assert.Equal(TextTrimming.EllipsisWord, roundTrippedText.Trimming);
        Assert.Equal(TextAutoShrinkMode.FontSize, roundTrippedText.AutoShrink);
        Assert.Equal(7, roundTrippedText.AutoShrinkMinSize);
        Assert.Equal(1.4, roundTrippedText.LineHeight);
        Assert.Equal(ReportBorderLines.All, roundTrippedText.BorderLines);
        Assert.Equal("#654321", roundTrippedText.BorderColor);
        Assert.Equal(1.5, roundTrippedText.BorderWidth);
        TableObject table = Assert.IsType<TableObject>(band.Components[2]);
        Assert.True(table.RepeatHeader);
        Assert.Equal([20d, 40d], table.Columns.Select(column => column.Width).ToArray());
        Assert.Equal(["LabelColumn", "ValueColumn"], table.Columns.Select(column => column.Name).ToArray());
        Assert.Equal(2, table.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal("Microsoft YaHei", table.Rows[0].Cells[0].FontFamily);
        Assert.Equal(14, table.Rows[0].Cells[0].FontSize);
        Assert.Equal("#112233", table.Rows[0].Cells[0].Foreground);
        Assert.Equal("#ddeeff", table.Rows[0].Cells[0].Background);
        Assert.True(table.Rows[0].Cells[0].Bold);
        Assert.True(table.Rows[0].Cells[0].Italic);
        Assert.Equal("#,##0.00", table.Rows[0].Cells[0].FormatString);
        Assert.Equal(TextHorizontalAlignment.Right, table.Rows[0].Cells[0].HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Bottom, table.Rows[0].Cells[0].VerticalAlignment);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, table.Rows[0].Cells[0].BorderLines);
        Assert.Equal("#336699", table.Rows[0].Cells[0].BorderColor);
        Assert.Equal(2, table.Rows[0].Cells[0].BorderWidth);
        MatrixObject roundTrippedMatrix = Assert.IsType<MatrixObject>(band.Components[5]);
        Assert.Equal(MatrixAggregateKind.Average, roundTrippedMatrix.AggregateKind);
        Assert.Equal(2, roundTrippedMatrix.RowDimensions.Count);
        Assert.Equal("城市", roundTrippedMatrix.RowDimensions[1].Title);
        Assert.Equal(ReportSortDirection.Descending, roundTrippedMatrix.RowDimensions[1].SortDirection);
        Assert.Equal(2, roundTrippedMatrix.ColumnDimensions.Count);
        Assert.Equal("月份", roundTrippedMatrix.ColumnDimensions[1].Title);
        Assert.Equal("未分类", roundTrippedMatrix.NullDimensionText);
        Assert.Equal("-", roundTrippedMatrix.EmptyCellText);
        Assert.Equal("总计", roundTrippedMatrix.TotalText);
        MatrixCellStyleRule matrixRule = Assert.Single(roundTrippedMatrix.CellStyleRules);
        Assert.Equal("高值", matrixRule.Name);
        Assert.Equal(100, matrixRule.MinimumValue);
        Assert.Equal(MatrixCellStyleTarget.All, matrixRule.Target);
        Assert.Equal("#FEE2E2", matrixRule.Background);
        Assert.True(matrixRule.Bold);
    }

    /// <summary>验证真实 FRX 常见的参数、混合字段文本和组件事件可以导入并参与布局。</summary>
    [Fact]
    public async Task FrxTemplateImportsParametersMixedTextAndEvents()
    {
        const string frx = """
            <Report ReportInfo.Name="兼容样本">
              <Dictionary><Parameter Name="Title" Description="标题" DataType="System.String" Expression="销售单" /><BusinessObjectDataSource Name="Orders" Alias="Orders" ReferenceName="Orders" /></Dictionary>
              <ReportPage Name="Page1"><DataBand Name="Data1" Height="37.8" DataSource="Orders">
                <TextObject Name="Mixed" Width="302.4" Height="18.9" Text="客户：[Orders.Name]，金额：[Orders.Amount]" BeforePrintEvent="Mixed_BeforePrint" ClickEvent="Mixed_Click" />
              </DataBand></ReportPage>
            </Report>
            """;
        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(frx));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(stream, new ReportLoadOptions());

        ReportParameter parameter = Assert.Single(report.Parameters);
        Assert.Equal("String", parameter.DataType);
        Assert.Equal("销售单", parameter.DefaultValue);
        TextObject text = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("客户：[Fields.Name]，金额：[Fields.Amount]", text.Text);
        Assert.Equal(2, text.ScriptEvents.Count);

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Orders", [new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "张三", ["Amount"] = 128.5m })]));
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => execution.CurrentRow?.Get(expression.Trim('[', ']').Replace("Fields.", string.Empty, StringComparison.OrdinalIgnoreCase)),
        });
        Assert.Equal("客户：张三，金额：128.5", Assert.IsType<TextLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content).Text);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string written = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("BeforePrintEvent=\"Mixed_BeforePrint\"", written, StringComparison.Ordinal);
        Assert.Contains("<Parameter", written, StringComparison.Ordinal);
    }

    /// <summary>验证真实 FRX 的嵌套分组和主从 DataBand 会按文档顺序展开并保留关系。</summary>
    [Fact]
    public async Task FrxTemplateImportsNestedBandHierarchy()
    {
        const string frx = """
            <Report ReportInfo.Name="嵌套 Band 样本">
              <ReportPage Name="Page1">
                <GroupHeaderBand Name="CategoryGroup" Height="18.9" Condition="[Orders.Category]">
                  <TextObject Name="GroupTitle" Width="151.2" Height="18.9" Text="[Orders.Category]" />
                  <DataBand Name="OrdersData" Height="37.8" DataSource="Orders">
                    <TextObject Name="OrderName" Width="151.2" Height="18.9" Text="[Orders.Name]" />
                    <DataBand Name="DetailsData" Height="18.9" DataSource="Details">
                      <TextObject Name="DetailName" Width="151.2" Height="18.9" Text="[Details.Name]" />
                    </DataBand>
                  </DataBand>
                  <GroupFooterBand Name="CategoryFooter" Height="18.9">
                    <TextObject Name="FooterText" Width="151.2" Height="18.9" Text="合计" />
                  </GroupFooterBand>
                </GroupHeaderBand>
              </ReportPage>
            </Report>
            """;

        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(frx));
        ReportDocument report = await new FrxReportTemplateSerializer().ReadAsync(stream, new ReportLoadOptions());

        Assert.Collection(report.Pages[0].Bands,
            group => Assert.Equal(ReportBandKind.GroupHeader, group.Kind),
            data => Assert.Equal("OrdersData", data.Name),
            detail => Assert.Equal("OrdersData", detail.ParentBandName),
            footer => Assert.Equal("CategoryGroup", footer.GroupHeaderName));
        Assert.Equal("[Fields.Name]", Assert.IsType<TextObject>(report.Pages[0].Bands[2].Components[0]).Expression);
    }
    /// <summary>验证统一模型的分组、主数据和明细数据带会写成规范嵌套 FRX，并可无损读回关系。</summary>
    [Fact]
    public async Task FrxTemplateRoundTripsNestedBandHierarchy()
    {
        ReportDocument source = new()
        {
            Name = "嵌套关系往返",
            Pages = [new ReportPage
            {
                Name = "Page1",
                Bands =
                [
                    new ReportBand { Name = "CategoryGroup", Kind = ReportBandKind.GroupHeader, Height = 5, GroupExpression = "[Fields.Category]" },
                    new ReportBand { Name = "OrdersData", Kind = ReportBandKind.Data, Height = 10, DataSourceName = "Orders" },
                    new ReportBand { Name = "DetailsData", Kind = ReportBandKind.Data, Height = 5, DataSourceName = "Details", ParentBandName = "OrdersData" },
                    new ReportBand { Name = "CategoryFooter", Kind = ReportBandKind.GroupFooter, Height = 5, GroupHeaderName = "CategoryGroup" },
                ],
            }],
        };

        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream output = new();
        await serializer.WriteAsync(source, output, new ReportSaveOptions());
        XDocument xml = XDocument.Parse(Encoding.UTF8.GetString(output.ToArray()).TrimStart('\uFEFF'));
        XElement group = Assert.Single(xml.Descendants("GroupHeaderBand"));
        XElement master = Assert.Single(group.Elements("DataBand"));
        Assert.Equal("OrdersData", master.Attribute("Name")?.Value);
        Assert.Equal("DetailsData", Assert.Single(master.Elements("DataBand")).Attribute("Name")?.Value);
        Assert.Equal("CategoryFooter", Assert.Single(group.Elements("GroupFooterBand")).Attribute("Name")?.Value);

        output.Position = 0;
        ReportDocument result = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Equal("OrdersData", result.Pages[0].Bands.Single(band => band.Name == "DetailsData").ParentBandName);
        Assert.Equal("CategoryGroup", result.Pages[0].Bands.Single(band => band.Name == "CategoryFooter").GroupHeaderName);
    }
    /// <summary>验证 FRX 对象级样式会覆盖命名样式并进入最终布局，供 HTML、PDF 和 XLSX 共用。</summary>
    [Fact]
    public async Task FrxInlineAppearanceOverridesNamedStyleInLayout()
    {
        ReportDocument report = new()
        {
            Styles = [new ReportStyle { Name = "Base", FontFamily = "Arial", FontSize = 9, Foreground = "#000000", Background = "#ffffff", Bold = true }],
            Pages = [new ReportPage
            {
                Bands = [new ReportBand
                {
                    Kind = ReportBandKind.PageHeader,
                    Components = [new TextObject { Name = "Styled", Text = "样式", Width = 40, Height = 8, StyleName = "Base", FontFamily = "SimSun", FontSize = 12, Foreground = "#123456", Background = "#eeeeee", Bold = false, Italic = true, WordWrap = false, Angle = 45, Trimming = TextTrimming.EllipsisWord, AutoShrink = TextAutoShrinkMode.FontSize, AutoShrinkMinSize = 7, LineHeight = 1.4, BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom, BorderColor = "#336699", BorderWidth = 2 }],
                }],
            }],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutComponent component = Assert.Single(layout.Pages[0].Bands[0].Components);
        Assert.Equal("SimSun", component.FontFamily);
        Assert.Equal(12, component.FontSize);
        Assert.Equal("#123456", component.Foreground);
        Assert.Equal("#eeeeee", component.Background);
        Assert.False(component.Bold);
        Assert.True(component.Italic);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, component.BorderLines);
        Assert.Equal("#336699", component.BorderColor);
        Assert.Equal(2, component.BorderWidth);

        RenderResult html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string htmlText = Encoding.UTF8.GetString(html.Content);
        Assert.Contains("border-left:2px solid #336699", htmlText, StringComparison.Ordinal);
        Assert.Contains("border-bottom:2px solid #336699", htmlText, StringComparison.Ordinal);
        Assert.DoesNotContain("border-right:2px solid #336699", htmlText, StringComparison.Ordinal);
        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf.Content, 0, 4), StringComparison.Ordinal);
    }
    /// <summary>验证查询参数、存储过程、主从关系和嵌套字段路径可从真实 Dictionary 样本导入并往返。</summary>
    [Fact]
    public async Task FrxDictionaryRoundTripsAdvancedSchema()
    {
        const string frx = """
            <Report ReportInfo.Name="高级字典">
              <Dictionary>
                <MsSqlDataConnection Name="MainDb" ConnectionString="Server=.;Database=Sales" />
                <TableDataSource Name="Customers" Alias="Customers" Connection="MainDb" TableName="dbo.Customers">
                  <Column Name="Id" DataType="System.Int32" />
                  <Column Name="Address" DataType="System.Object"><Column Name="City" Alias="城市" DataType="System.String" /></Column>
                </TableDataSource>
                <TableDataSource Name="Orders" Alias="Orders" Connection="MainDb" CommandType="StoredProcedure" ProcedureName="dbo.GetOrders">
                  <CommandParameter Name="CustomerId" DataType="System.Int32" Expression="[Parameters.CustomerId]" DefaultValue="0" />
                  <Column Name="CustomerId" DataType="System.Int32" />
                </TableDataSource>
                <Relation Name="CustomerOrders" ParentDataSource="Customers" ChildDataSource="Orders" ParentColumns="Id" ChildColumns="CustomerId" Enabled="true" />
              </Dictionary>
              <ReportPage Name="Page1">
                <DataBand Name="CustomersData" Height="18.9" DataSource="Customers">
                  <TextObject Name="CustomerName" Width="151.2" Height="18.9" Text="[Customers.Name]" />
                  <DataBand Name="OrdersData" Height="18.9" DataSource="Orders" Relation="CustomerOrders">
                    <TextObject Name="OrderNumber" Width="151.2" Height="18.9" Text="[Orders.Number]" />
                  </DataBand>
                </DataBand>
              </ReportPage>
            </Report>
            """;

        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream input = new(Encoding.UTF8.GetBytes(frx));
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportDataSource customers = report.DataSources.Single(source => source.Name == "Customers");
        Assert.Equal("Address.City", customers.Fields.Single(field => field.Name == "City").Path);
        ReportDataSource orders = report.DataSources.Single(source => source.Name == "Orders");
        Assert.True(orders.IsStoredProcedure);
        Assert.Equal("dbo.GetOrders", orders.Query);
        ReportDataParameter parameter = Assert.Single(orders.Parameters);
        Assert.Equal("[Parameters.CustomerId]", parameter.Expression);
        ReportDataRelation relation = Assert.Single(report.DataRelations);
        Assert.Equal("Customers", relation.ParentDataSourceName);
        Assert.Equal("Orders", relation.ChildDataSourceName);
        Assert.Equal("CustomerOrders", report.Pages[0].Bands.Single(band => band.Name == "OrdersData").RelationName);
        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Customers", [new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Name"] = "客户甲" }), new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = "客户乙" })]));
        execution.SetTable(new ReportDataTable("Orders", [new ReportDataRow(new Dictionary<string, object?> { ["CustomerId"] = 2, ["Number"] = "B-001" }), new ReportDataRow(new Dictionary<string, object?> { ["CustomerId"] = 1, ["Number"] = "A-001" })]));
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument relationLayout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions { ExecutionContext = execution, EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }) });
        List<string> relationValues = relationLayout.Pages.SelectMany(page => page.Bands).Where(band => band.Kind == ReportBandKind.Data).Select(band => Assert.IsType<TextLayoutContent>(band.Components[0].Content).Text).ToList();
        Assert.Equal(["客户甲", "A-001", "客户乙", "B-001"], relationValues);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("CommandType=\"StoredProcedure\"", xml, StringComparison.Ordinal);
        Assert.Contains("<CommandParameter", xml, StringComparison.Ordinal);
        Assert.Contains("PropName=\"Address.City\"", xml, StringComparison.Ordinal);
        Assert.Contains("<Relation", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument result = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Single(result.DataRelations);
        Assert.Equal("CustomerOrders", result.Pages[0].Bands.Single(band => band.Name == "OrdersData").RelationName);
        Assert.True(result.DataSources.Single(source => source.Name == "Orders").IsStoredProcedure);
        Assert.Equal("Address.City", result.DataSources.Single(source => source.Name == "Customers").Fields.Single(field => field.Name == "City").Path);
    }

    /// <summary>验证命名样式的分类应用开关与边框继承进入统一布局，组件显式边框仍具有最高优先级。</summary>
    [Fact]
    public async Task FrxNamedStyleAppliesEnabledCategoriesAndBorderInheritance()
    {
        ReportDocument report = new()
        {
            Styles = [new ReportStyle { Name = "票据框", FontFamily = "Microsoft YaHei", FontSize = 18, Foreground = "#112233", Background = "#ddeeff", Bold = true, BorderLines = ReportBorderLines.Top | ReportBorderLines.Bottom, BorderColor = "#336699", BorderWidth = 2, ApplyFont = false, ApplyTextFill = true, ApplyFill = false, ApplyBorder = true }],
            Pages = [new ReportPage { Bands = [new ReportBand { Kind = ReportBandKind.PageHeader, Components =
            [
                new TextObject { Name = "Inherited", Text = "继承", Width = 40, Height = 8, StyleName = "票据框" },
                new TextObject { Name = "Override", Text = "覆盖", Left = 45, Width = 40, Height = 8, StyleName = "票据框", BorderLines = ReportBorderLines.Left, BorderColor = "#ff0000", BorderWidth = 1 },
            ] }] }],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutComponent inherited = layout.Pages[0].Bands[0].Components[0];
        Assert.Null(inherited.FontFamily);
        Assert.Null(inherited.FontSize);
        Assert.False(inherited.Bold);
        Assert.Equal("#112233", inherited.Foreground);
        Assert.Null(inherited.Background);
        Assert.Equal(ReportBorderLines.Top | ReportBorderLines.Bottom, inherited.BorderLines);
        Assert.Equal("#336699", inherited.BorderColor);
        Assert.Equal(2, inherited.BorderWidth);

        LayoutComponent overridden = layout.Pages[0].Bands[0].Components[1];
        Assert.Equal(ReportBorderLines.Left, overridden.BorderLines);
        Assert.Equal("#ff0000", overridden.BorderColor);
        Assert.Equal(1, overridden.BorderWidth);
    }

    /// <summary>
    /// 验证真实 FastReport TableColumn 名称和不等宽列可以导入、布局、HTML 输出并重新写回。
    /// </summary>
    [Fact]
    public async Task FrxTemplatePreservesUnevenTableColumnsFromSample()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-table-columns.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        TableObject table = Assert.IsType<TableObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        Assert.Equal(["CodeColumn", "NameColumn", "AmountColumn"], table.Columns.Select(column => column.Name).ToArray());
        Assert.Collection(table.Columns,
            column => Assert.InRange(column.Width, 19.99, 20.01),
            column => Assert.InRange(column.Width, 44.99, 45.01),
            column => Assert.InRange(column.Width, 34.99, 35.01));
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        TableLayoutContent content = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands[0].Components).Content);
        Assert.Collection(content.ResolveColumnWidths(100),
            width => Assert.InRange(width, 19.99, 20.01),
            width => Assert.InRange(width, 44.99, 45.01),
            width => Assert.InRange(width, 34.99, 35.01));
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("width:20%", html, StringComparison.Ordinal);
        Assert.Contains("width:45%", html, StringComparison.Ordinal);
        Assert.Contains("width:35%", html, StringComparison.Ordinal);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        XElement[] writtenColumns = XDocument.Parse(xml.TrimStart('\uFEFF')).Descendants("TableColumn").ToArray();
        Assert.Equal(["CodeColumn", "NameColumn", "AmountColumn"], writtenColumns.Select(column => (string?)column.Attribute("Name")));
        Assert.All(writtenColumns, column => Assert.True(double.TryParse((string?)column.Attribute("Width"), System.Globalization.CultureInfo.InvariantCulture, out double width) && width > 0));
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        TableObject result = Assert.IsType<TableObject>(Assert.Single(roundTripped.Pages[0].Bands[0].Components));
        Assert.Collection(result.Columns,
            column => Assert.InRange(column.Width, 19.99, 20.01),
            column => Assert.InRange(column.Width, 44.99, 45.01),
            column => Assert.InRange(column.Width, 34.99, 35.01));
    }

    /// <summary>
    /// 验证真实 FRX 复杂表头的横向、纵向合并在导入、布局、HTML 和重新写回后保持一致。
    /// </summary>
    [Fact]
    public async Task FrxTemplatePreservesMergedTableHeaderFromSample()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-table-merged-header.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        TableObject table = Assert.IsType<TableObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        Assert.Equal(3, table.Columns.Count);
        Assert.Equal(3, table.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(2, table.Rows[1].Cells[0].RowSpan);
        Assert.Equal(2, table.Rows[2].Cells.Count);
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        TableLayoutContent content = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands[0].Components).Content);
        Assert.Equal(3, content.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(2, content.Rows[1].Cells[0].RowSpan);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("colspan=\"3\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("rowspan=\"2\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("销售汇总", html, StringComparison.Ordinal);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("ColSpan=\"3\"", xml, StringComparison.Ordinal);
        Assert.Contains("RowSpan=\"2\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        TableObject result = Assert.IsType<TableObject>(Assert.Single(roundTripped.Pages[0].Bands[0].Components));
        Assert.Equal(3, result.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(2, result.Rows[1].Cells[0].RowSpan);
    }

    /// <summary>
    /// 验证真实 FastReport 风格的 SeriesData 容器、不同版本字段列名称和未知商业属性可以安全导入并重新写出。
    /// </summary>
    [Fact]
    public async Task FrxTemplateImportsNestedCommercialChartSeriesSample()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-chart-series.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ChartObject chart = Assert.IsType<ChartObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        Assert.Equal(ChartKind.Line, chart.Kind);
        Assert.Equal("Orders", chart.DataSourceName);
        Assert.Equal("[Fields.Month]", chart.CategoryExpression);
        Assert.Equal(["销售额", "成本"], chart.Series.Select(series => series.Name));
        Assert.Equal([ChartKind.Line, ChartKind.Bar], chart.Series.Select(series => series.Kind));
        Assert.Equal(["[Fields.Sales]", "[Fields.Cost]"], chart.Series.Select(series => series.ValueExpression));
        Assert.Equal("#0969da", chart.Series[0].Color, ignoreCase: true);
        Assert.Equal("#2da44e", chart.Series[1].Color, ignoreCase: true);
        Assert.Equal("Orders", chart.Series[0].DataSourceName);
        Assert.Equal("[Fields.Month]", chart.Series[1].CategoryExpression);
        Assert.Equal("Circle", chart.Series[0].MarkerStyle);
        Assert.Equal("KeepMeImportable", chart.Series[1].FrxOptions["UnknownCommercialOption"]);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<SeriesData>", xml, StringComparison.Ordinal);
        Assert.Contains("ValueColumn=\"[Orders.Sales]\"", xml, StringComparison.Ordinal);
        Assert.Contains("Label=\"[Orders.Month]\"", xml, StringComparison.Ordinal);
        Assert.Contains("MarkerStyle=\"Circle\"", xml, StringComparison.Ordinal);
        Assert.Contains("UnknownCommercialOption=\"KeepMeImportable\"", xml, StringComparison.Ordinal);
        Assert.Contains("SeriesType=\"Bar\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        ChartObject result = Assert.IsType<ChartObject>(Assert.Single(roundTripped.Pages[0].Bands[0].Components));
        Assert.Equal(2, result.Series.Count);
        Assert.Equal(ChartKind.Bar, result.Series[1].Kind);
        Assert.Equal("[Fields.Cost]", result.Series[1].ValueExpression);
        Assert.Equal("KeepMeImportable", result.Series[1].FrxOptions["UnknownCommercialOption"]);
    }

    /// <summary>
    /// 验证真实 FRX 文件中的多级 CalculatedColumn 与 Sort 集合可共同驱动过滤、稳定排序和文本布局。
    /// </summary>
    [Fact]
    public async Task FrxCalculatedFieldsAndBandSortsDriveLayoutFromSampleFile()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-calculated-fields.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportDataSource source = Assert.Single(report.DataSources);
        Assert.Equal("[Fields.Price] * [Fields.Quantity]", source.Fields.Single(field => field.Name == "Total").Expression);
        Assert.Equal("[Fields.Total] * 0.1", source.Fields.Single(field => field.Name == "Tax").Expression);
        ReportBand band = Assert.Single(report.Pages[0].Bands);
        Assert.Equal("[Fields.Total] >= 10", band.FilterExpression);
        Assert.Equal(["[Fields.Total]", "[Fields.Name]"], band.Sorts.Select(sort => sort.Expression));
        Assert.Equal([ReportSortDirection.Descending, ReportSortDirection.Ascending], band.Sorts.Select(sort => sort.Direction));

        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Items",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "Filtered", ["Price"] = 4m, ["Quantity"] = 2 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "High", ["Price"] = 6m, ["Quantity"] = 3 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "Beta", ["Price"] = 6m, ["Quantity"] = 2 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "Alpha", ["Price"] = 3m, ["Quantity"] = 4 }),
        ]));
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        List<LayoutBand> dataBands = layout.Pages.SelectMany(page => page.Bands).Where(item => item.Kind == ReportBandKind.Data).ToList();
        Assert.Equal(3, dataBands.Count);
        Assert.Equal(["High", "Alpha", "Beta"], dataBands.Select(item => Assert.IsType<TextLayoutContent>(item.Components[0].Content).Text));
        Assert.Equal(["18", "12", "12"], dataBands.Select(item => Assert.IsType<TextLayoutContent>(item.Components[1].Content).Text));
        Assert.Equal(["1.8", "1.2", "1.2"], dataBands.Select(item => Assert.IsType<TextLayoutContent>(item.Components[2].Content).Text));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<CalculatedColumn", xml, StringComparison.Ordinal);
        Assert.Contains("<Sort Expression=\"[Items.Total]\" Descending=\"true\"", xml, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>验证真实 FRX 中多级关系字段路径在计算字段、过滤、排序和文本对象之间保持一致并可写回。</summary>
    [Fact]
    public async Task FrxRelationNavigationExpressionsRoundTripFromSampleFile()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-relation-navigation.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        Assert.Equal(2, report.DataRelations.Count);
        ReportDataSource products = report.DataSources.Single(source => source.Name == "Products");
        Assert.Equal("[Fields.Categories.Departments.Name]", products.Fields.Single(field => field.Name == "DepartmentName").Expression);
        ReportBand band = Assert.Single(report.Pages[0].Bands);
        Assert.Equal("[Fields.Categories.Region] == \"North\"", band.FilterExpression);
        Assert.Equal("[Fields.Categories.Name]", Assert.Single(band.Sorts).Expression);
        Assert.Equal("[Fields.Categories.Name]", Assert.IsType<TextObject>(band.Components[1]).Expression);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("Expression=\"[Products.Categories.Departments.Name]\"", xml, StringComparison.Ordinal);
        Assert.Contains("Filter=\"[Products.Categories.Region] == &quot;North&quot;\"", xml, StringComparison.Ordinal);
        Assert.Contains("Expression=\"[Products.Categories.Name]\"", xml, StringComparison.Ordinal);
        Assert.Contains("Text=\"[Products.Categories.Name]\"", xml, StringComparison.Ordinal);
    }
    /// <summary>验证真实 Provider 样本的通用连接配置和未知插件属性可双向无损往返。</summary>
    [Fact]
    public async Task FrxProviderOptionsRoundTripFromSampleFile()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-provider-options.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportDataConnection connection = Assert.Single(report.DataConnections);
        Assert.Equal("OracleDataConnection", connection.Provider);
        Assert.True(connection.LoginPrompt);
        Assert.Equal(120, connection.CommandTimeout);
        Assert.True(connection.CanContainProcedures);
        Assert.Equal("500", connection.ProviderOptions["FetchSize"]);
        Assert.Equal("true", connection.ProviderOptions["UseUnicode"]);
        Assert.Equal("Direct", connection.ProviderOptions["CustomPluginMode"]);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("LoginPrompt=\"true\"", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CommandTimeout=\"120\"", xml, StringComparison.Ordinal);
        Assert.Contains("CanContainProcedures=\"true\"", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FetchSize=\"500\"", xml, StringComparison.Ordinal);
        Assert.Contains("CustomPluginMode=\"Direct\"", xml, StringComparison.Ordinal);

        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        ReportDataConnection result = Assert.Single(roundTripped.DataConnections);
        Assert.Equal(connection.ProviderOptions, result.ProviderOptions);
        Assert.Equal(120, result.CommandTimeout);
    }

    /// <summary>验证扩展属性不能覆盖强类型连接属性，非法 XML 名称也不会破坏 FRX 写出。</summary>
    [Fact]
    public async Task FrxProviderOptionsCannotOverrideKnownConnectionAttributes()
    {
        ReportDocument report = new()
        {
            DataConnections =
            [
                new ReportDataConnection
                {
                    Name = "Main",
                    Alias = "强类型别名",
                    Enabled = false,
                    ReferenceName = "Host.Strong",
                    Provider = "MsSqlDataConnection",
                    CommandTimeout = 60,
                    ProviderOptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["CommandTimeout"] = "999",
                        ["Alias"] = "扩展包别名",
                        ["Enabled"] = "true",
                        ["ReferenceName"] = "Host.Extension",
                        ["bad option"] = "ignored",
                        ["ApplicationName"] = "ArtsReport",
                    },
                },
            ],
        };
        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream output = new();

        await serializer.WriteAsync(report, output, new ReportSaveOptions());

        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(xml, "CommandTimeout=").Cast<System.Text.RegularExpressions.Match>());
        Assert.Contains("CommandTimeout=\"60\"", xml, StringComparison.Ordinal);
        Assert.Contains("Alias=\"强类型别名\"", xml, StringComparison.Ordinal);
        Assert.Contains("Enabled=\"false\"", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ReferenceName=\"Host.Strong\"", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("扩展包别名", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("Host.Extension", xml, StringComparison.Ordinal);
        Assert.Contains("ApplicationName=\"ArtsReport\"", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("bad option", xml, StringComparison.Ordinal);
    }

    /// <summary>验证连接节点内嵌 TableDataSource 时可推断归属，并按商业版父子结构双向写回。</summary>
    [Fact]
    public async Task FrxNestedDataConnectionRoundTripsParentOwnership()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-nested-data-connection.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportDataConnection connection = Assert.Single(report.DataConnections);
        ReportDataSource source = Assert.Single(report.DataSources);
        Assert.Equal("MainDb", connection.Name);
        Assert.Equal("主业务库", connection.Alias);
        Assert.False(connection.Enabled);
        Assert.Equal("Host.MainDb", connection.ReferenceName);
        Assert.Equal("OrdersTable", source.Name);
        Assert.Equal("订单", source.Alias);
        Assert.False(source.Enabled);
        Assert.Equal("Host.Orders", source.ReferenceName);
        Assert.Equal("MainDb", source.ConnectionName);
        ReportBand dataBand = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Equal("OrdersTable", dataBand.DataSourceName);
        Assert.Equal("[Fields.CustomerName]", Assert.IsType<TextObject>(Assert.Single(dataBand.Components)).Expression);
        Assert.Equal(ReportDataSourceKind.Sql, source.Kind);
        Assert.Equal(2, source.Fields.Count);
        Assert.Equal("[Parameters.MinimumId]", Assert.Single(source.Parameters).Expression);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument written = XDocument.Load(output);
        XElement writtenConnection = Assert.Single(written.Descendants("MsSqlDataConnection"));
        XElement writtenSource = Assert.Single(writtenConnection.Elements("TableDataSource"));
        Assert.Equal("主业务库", writtenConnection.Attribute("Alias")?.Value);
        Assert.Equal("false", writtenConnection.Attribute("Enabled")?.Value, ignoreCase: true);
        Assert.Equal("Host.MainDb", writtenConnection.Attribute("ReferenceName")?.Value);
        Assert.Equal("OrdersTable", writtenSource.Attribute("Name")?.Value);
        Assert.Equal("订单", writtenSource.Attribute("Alias")?.Value);
        Assert.Equal("false", writtenSource.Attribute("Enabled")?.Value, ignoreCase: true);
        Assert.Equal("Host.Orders", writtenSource.Attribute("ReferenceName")?.Value);
        Assert.Null(writtenSource.Attribute("Connection"));

        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        ReportDataSource roundTrippedSource = Assert.Single(roundTripped.DataSources);
        Assert.Equal("OrdersTable", roundTrippedSource.Name);
        Assert.Equal("订单", roundTrippedSource.Alias);
        Assert.Equal("MainDb", roundTrippedSource.ConnectionName);
    }

    /// <summary>验证 GrowToBottom 使用 Band 的运行时最终高度，并在真实 FRX 文件中双向往返。</summary>
    [Fact]
    public async Task FrxGrowToBottomUsesDynamicBandHeightAndRoundTrips()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-grow-to-bottom.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportBand sourceBand = Assert.Single(Assert.Single(report.Pages).Bands);
        ShapeObject sourceBackground = Assert.IsType<ShapeObject>(sourceBand.Components.Single(component => component.Name == "StretchBackground"));
        Assert.True(sourceBackground.GrowToBottom);
        Assert.False(sourceBand.Components.Single(component => component.Name == "FixedLabel").GrowToBottom);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutBand layoutBand = Assert.Single(Assert.Single(layout.Pages).Bands);
        LayoutComponent growingText = layoutBand.Components.Single(component => component.SourceName == "GrowingText");
        LayoutComponent background = layoutBand.Components.Single(component => component.SourceName == "StretchBackground");
        LayoutComponent fixedLabel = layoutBand.Components.Single(component => component.SourceName == "FixedLabel");

        Assert.True(layoutBand.Bounds.Height > sourceBand.Height);
        Assert.Equal(layoutBand.Bounds.Bottom, background.Bounds.Bottom, precision: 5);
        Assert.Equal(sourceBackground.Top, background.Bounds.Top - layoutBand.Bounds.Top, precision: 5);
        Assert.Equal(2, fixedLabel.Bounds.Height, precision: 2);
        Assert.True(growingText.Bounds.Height > 2);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("Name=\"StretchBackground\"", xml, StringComparison.Ordinal);
        Assert.Contains("GrowToBottom=\"true\"", xml, StringComparison.OrdinalIgnoreCase);

        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.True(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "StretchBackground").GrowToBottom);
    }

    /// <summary>验证 ShiftMode 的链式位移、水平重叠判定和 FRX 枚举双向往返。</summary>
    [Fact]
    public async Task FrxShiftModeMatchesFastReportPropagationRules()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-shift-mode.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand sourceBand = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Equal(ReportComponentShiftMode.Always, sourceBand.Components.Single(component => component.Name == "AlwaysTarget").ShiftMode);
        Assert.Equal(ReportComponentShiftMode.WhenOverlapped, sourceBand.Components.Single(component => component.Name == "OverlapTarget").ShiftMode);
        Assert.Equal(ReportComponentShiftMode.Never, sourceBand.Components.Single(component => component.Name == "NeverTarget").ShiftMode);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutBand band = Assert.Single(Assert.Single(layout.Pages).Bands);
        LayoutComponent first = band.Components.Single(component => component.SourceName == "FirstGrowing");
        LayoutComponent second = band.Components.Single(component => component.SourceName == "SecondGrowing");
        ReportComponent firstSource = sourceBand.Components.Single(component => component.Name == "FirstGrowing");
        ReportComponent secondSource = sourceBand.Components.Single(component => component.Name == "SecondGrowing");
        ReportComponent alwaysSource = sourceBand.Components.Single(component => component.Name == "AlwaysTarget");
        ReportComponent separateSource = sourceBand.Components.Single(component => component.Name == "SeparateTarget");
        ReportComponent neverSource = sourceBand.Components.Single(component => component.Name == "NeverTarget");
        double firstDelta = first.Bounds.Height - firstSource.Height;
        double secondDelta = second.Bounds.Height - secondSource.Height;
        double chainedTop = alwaysSource.Top + firstDelta + secondDelta;

        Assert.True(firstDelta > 0);
        Assert.True(secondDelta > 0);
        Assert.Equal(secondSource.Top + firstDelta, second.Bounds.Top - band.Bounds.Top, precision: 5);
        Assert.Equal(chainedTop, band.Components.Single(component => component.SourceName == "AlwaysTarget").Bounds.Top - band.Bounds.Top, precision: 5);
        Assert.Equal(chainedTop, band.Components.Single(component => component.SourceName == "OverlapTarget").Bounds.Top - band.Bounds.Top, precision: 5);
        Assert.Equal(separateSource.Top, band.Components.Single(component => component.SourceName == "SeparateTarget").Bounds.Top - band.Bounds.Top, precision: 5);
        Assert.Equal(neverSource.Top, band.Components.Single(component => component.SourceName == "NeverTarget").Bounds.Top - band.Bounds.Top, precision: 5);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("ShiftMode=\"WhenOverlapped\"", xml, StringComparison.Ordinal);
        Assert.Contains("ShiftMode=\"Never\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Equal(ReportComponentShiftMode.WhenOverlapped, roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "OverlapTarget").ShiftMode);
    }

    /// <summary>验证上方组件 CanShrink 后，Always 目标按负高度差向上移动。</summary>
    [Fact]
    public async Task ReportLayoutShiftModePropagatesCanShrinkUpward()
    {
        TextObject shrinking = new() { Name = "Shrinking", Left = 0, Top = 0, Width = 30, Height = 10, CanShrink = true, Text = "短文本" };
        TextObject target = new() { Name = "Target", Left = 40, Top = 12, Width = 20, Height = 3, ShiftMode = ReportComponentShiftMode.Always, Text = "跟随" };
        ReportBand sourceBand = new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 40, Components = [shrinking, target] };
        ReportDocument report = new() { Pages = [new ReportPage { Bands = [sourceBand] }] };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());

        LayoutBand band = Assert.Single(Assert.Single(layout.Pages).Bands);
        LayoutComponent shrinkingLayout = band.Components.Single(component => component.SourceName == "Shrinking");
        LayoutComponent targetLayout = band.Components.Single(component => component.SourceName == "Target");
        double shrinkDelta = shrinkingLayout.Bounds.Height - shrinking.Height;
        Assert.True(shrinkDelta < 0);
        Assert.Equal(target.Top + shrinkDelta, targetLayout.Bounds.Top - band.Bounds.Top, precision: 5);
    }

    /// <summary>验证 Anchor 与 Dock 在动态高度和双栏容器中按 FastReport 创建顺序布局并可双向往返。</summary>
    [Fact]
    public async Task FrxAnchorAndDockUseRuntimeBandContainerAndRoundTrip()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-anchor-dock.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);

        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand sourceBand = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Equal(ReportDockStyle.Top, sourceBand.Components.Single(component => component.Name == "DockTop").Dock);
        Assert.Equal(ReportDockStyle.Fill, sourceBand.Components.Single(component => component.Name == "DockFill").Dock);
        Assert.Equal(ReportAnchorStyles.Left | ReportAnchorStyles.Bottom, sourceBand.Components.Single(component => component.Name == "BottomAnchor").Anchor);
        Assert.Equal(ReportAnchorStyles.None, sourceBand.Components.Single(component => component.Name == "CenterAnchor").Anchor);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        List<LayoutBand> bands = Assert.Single(layout.Pages).Bands.Where(band => band.SourceName == "Data1").ToList();
        Assert.Equal(2, bands.Count);
        Assert.All(bands, band => Assert.Equal(sourceBand.ColumnWidth, band.Bounds.Width, precision: 5));

        double dynamicDelta = bands[0].Bounds.Height - sourceBand.Height;
        Assert.True(dynamicDelta > 0);
        for (int columnIndex = 0; columnIndex < bands.Count; columnIndex++)
        {
            LayoutBand band = bands[columnIndex];
            double containerLeft = report.Pages[0].Settings.LeftMargin + columnIndex * sourceBand.ColumnWidth;
            LayoutComponent dockTop = band.Components.Single(component => component.SourceName == "DockTop");
            LayoutComponent dockLeft = band.Components.Single(component => component.SourceName == "DockLeft");
            LayoutComponent dockFill = band.Components.Single(component => component.SourceName == "DockFill");
            LayoutComponent bottom = band.Components.Single(component => component.SourceName == "BottomAnchor");
            LayoutComponent stretch = band.Components.Single(component => component.SourceName == "StretchAnchor");
            LayoutComponent center = band.Components.Single(component => component.SourceName == "CenterAnchor");

            Assert.Equal(containerLeft, dockTop.Bounds.Left, precision: 5);
            Assert.Equal(sourceBand.ColumnWidth, dockTop.Bounds.Width, precision: 5);
            Assert.Equal(containerLeft, dockLeft.Bounds.Left, precision: 5);
            Assert.Equal(dockTop.Bounds.Bottom, dockLeft.Bounds.Top, precision: 5);
            Assert.Equal(band.Bounds.Height - dockTop.Bounds.Height, dockLeft.Bounds.Height, precision: 5);
            Assert.Equal(containerLeft + dockLeft.Bounds.Width, dockFill.Bounds.Left, precision: 5);
            Assert.Equal(sourceBand.ColumnWidth - dockLeft.Bounds.Width, dockFill.Bounds.Width, precision: 5);
            Assert.Equal(dockLeft.Bounds.Top, dockFill.Bounds.Top, precision: 5);
            Assert.Equal(dockLeft.Bounds.Height, dockFill.Bounds.Height, precision: 5);
            Assert.Equal(sourceBand.Components.Single(component => component.Name == "BottomAnchor").Top + dynamicDelta,
                bottom.Bounds.Top - band.Bounds.Top, precision: 5);
            Assert.Equal(sourceBand.Components.Single(component => component.Name == "StretchAnchor").Height + dynamicDelta,
                stretch.Bounds.Height, precision: 5);
            Assert.Equal(sourceBand.Components.Single(component => component.Name == "CenterAnchor").Top + (dynamicDelta / 2),
                center.Bounds.Top - band.Bounds.Top, precision: 5);
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("Anchor=\"Left, Bottom\"", xml, StringComparison.Ordinal);
        Assert.Contains("Dock=\"Fill\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Equal(ReportDockStyle.Fill, roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "DockFill").Dock);
    }

    /// <summary>验证 FastReport SubreportObject 的内部 ReportPage 引用可导入、实际展开并无损写回。</summary>
    [Fact]
    public async Task FrxInternalPageSubreportExpandsAndRoundTrips()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-subreport-page.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        Assert.Equal(2, report.Pages.Count);
        SubreportObject subreport = Assert.IsType<SubreportObject>(report.Pages[0].Bands[0].Components.Single(component => component.Name == "Subreport1"));
        Assert.Equal("Page2", subreport.ReportPageName);
        Assert.Equal("Page2", subreport.TemplateReference);
        ReportDocument resolved = Assert.IsType<ReportDocument>(report.ResolveSubreport(subreport));
        Assert.Same(report.Pages[1], Assert.Single(resolved.Pages));
        Assert.Same(report.DataSources, resolved.DataSources);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions { ResolveSubreport = report.ResolveSubreport });
        LayoutComponent layoutSubreport = layout.Pages[0].Bands.SelectMany(band => band.Components).Single(component => component.SourceName == "Subreport1");
        SubreportLayoutContent content = Assert.IsType<SubreportLayoutContent>(layoutSubreport.Content);
        Assert.Contains(content.ExpandedComponents, component => component.SourceName == "DetailText");
        Assert.Null(content.DiagnosticMessage);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<SubreportObject", xml, StringComparison.Ordinal);
        Assert.Contains("ReportPage=\"Page2\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        SubreportObject roundTrippedSubreport = Assert.IsType<SubreportObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "Subreport1"));
        Assert.Equal("Page2", roundTrippedSubreport.ReportPageName);
    }

    /// <summary>验证 ChildBand 每次紧随父 DataBand 输出、继承记录上下文并保持递归嵌套往返。</summary>
    [Fact]
    public async Task FrxChildBandRepeatsAfterEveryParentRowAndRoundTrips()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-child-band.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        Assert.Equal(3, report.Pages[0].Bands.Count);
        ReportBand data = report.Pages[0].Bands.Single(band => band.Name == "Data1");
        ReportBand child = report.Pages[0].Bands.Single(band => band.Name == "Child1");
        ReportBand nested = report.Pages[0].Bands.Single(band => band.Name == "Child2");
        Assert.Equal(ReportBandKind.Child, child.Kind);
        Assert.Equal("Data1", child.ParentBandName);
        Assert.Equal(ReportBandKind.Child, nested.Kind);
        Assert.Equal("Child1", nested.ParentBandName);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        string[] sequence = Assert.Single(layout.Pages).Bands.Select(band => band.SourceName).ToArray();
        Assert.Equal(["Data1", "Child1", "Child2", "Data1", "Child1", "Child2"], sequence);
        Assert.Equal(2, layout.Pages[0].Bands.Count(band => band.Kind == ReportBandKind.Child && band.SourceName == "Child1"));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument document = await XDocument.LoadAsync(output, LoadOptions.None, CancellationToken.None);
        XElement dataElement = Assert.Single(document.Descendants("DataBand"));
        XElement childElement = Assert.Single(dataElement.Elements("ChildBand"));
        Assert.Equal("Child1", childElement.Attribute("Name")?.Value);
        Assert.Equal("Child2", Assert.Single(childElement.Elements("ChildBand")).Attribute("Name")?.Value);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Equal(ReportBandKind.Child, roundTripped.Pages[0].Bands.Single(band => band.Name == "Child1").Kind);
        Assert.Equal(data.Name, roundTripped.Pages[0].Bands.Single(band => band.Name == "Child1").ParentBandName);
    }

    /// <summary>验证 OverlayBand 在每个物理页作为背景输出一次，且不挤占正文流空间并可无损往返。</summary>
    [Fact]
    public async Task FrxOverlayBandRepeatsBehindEveryPhysicalPageWithoutConsumingFlowSpace()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-overlay-band.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ReportBand overlay = report.Pages[0].Bands.Single(band => band.Name == "Overlay1");
        Assert.Equal(ReportBandKind.Overlay, overlay.Kind);
        Assert.Equal(50, overlay.Height, precision: 5);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        Assert.Equal(3, layout.Pages.Count);
        Assert.Equal(12, layout.Pages.SelectMany(page => page.Bands).Count(band => band.SourceName == "Data1"));
        foreach (ReportLayoutPage page in layout.Pages)
        {
            LayoutBand pageOverlay = Assert.Single(page.Bands.Where(band => band.Kind == ReportBandKind.Overlay));
            Assert.Same(pageOverlay, page.Bands[0]);
            Assert.Equal(5, pageOverlay.Bounds.Top, precision: 5);
            Assert.Equal(50, pageOverlay.Bounds.Height, precision: 5);
            Assert.Equal(5, page.Bands.First(band => band.Kind == ReportBandKind.Data).Bounds.Top, precision: 5);
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<OverlayBand", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Equal(ReportBandKind.Overlay, roundTripped.Pages[0].Bands.Single(band => band.Name == "Overlay1").Kind);
    }

    /// <summary>验证 ContainerObject 保留多级相对坐标、按子对象增长，并由 HTML/PDF 递归渲染和 FRX 往返。</summary>
    [Fact]
    public async Task FrxContainerObjectPreservesNestedHierarchyAndRendersChildren()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-container-object.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ContainerObject card = Assert.IsType<ContainerObject>(Assert.Single(report.Pages[0].Bands).Components.Single());
        Assert.Equal(3, card.Components.Count);
        ContainerObject inner = Assert.IsType<ContainerObject>(card.Components.Single(component => component.Name == "Inner"));
        Assert.IsType<TextObject>(Assert.Single(inner.Components));
        Assert.Equal(10, inner.Left, precision: 5);
        Assert.Equal(10, inner.Top, precision: 5);

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutComponent cardLayout = Assert.Single(Assert.Single(layout.Pages).Bands).Components.Single();
        ContainerLayoutContent cardContent = Assert.IsType<ContainerLayoutContent>(cardLayout.Content);
        Assert.Equal(27, cardLayout.Bounds.Height, precision: 5);
        LayoutComponent innerLayout = cardContent.Components.Single(component => component.SourceName == "Inner");
        ContainerLayoutContent innerContent = Assert.IsType<ContainerLayoutContent>(innerLayout.Content);
        Assert.Equal(3, innerContent.Components.Single().Bounds.Left, precision: 5);
        Assert.Equal(2, innerContent.Components.Single().Bounds.Top, precision: 5);

        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("container-object", html, StringComparison.Ordinal);
        Assert.Contains("嵌套内容", html, StringComparison.Ordinal);
        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        Assert.True(pdf.Content.Length > 100);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        XDocument document = await XDocument.LoadAsync(output, LoadOptions.None, CancellationToken.None);
        XElement cardElement = Assert.Single(document.Descendants("ContainerObject").Where(element => element.Attribute("Name")?.Value == "Card"));
        XElement innerElement = Assert.Single(cardElement.Elements("ContainerObject"));
        Assert.Equal("InnerText", Assert.Single(innerElement.Elements("TextObject")).Attribute("Name")?.Value);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        ContainerObject roundTrippedCard = Assert.IsType<ContainerObject>(roundTripped.Pages[0].Bands[0].Components[0]);
        Assert.IsType<ContainerObject>(roundTrippedCard.Components.Single(component => component.Name == "Inner"));

        // ContainerObject 是统一模型的正式多态类型，JSON 与 XML 不能只在 FRX 通道中可用。
        foreach (IReportTemplateSerializer nativeSerializer in new IReportTemplateSerializer[] { new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer() })
        {
            await using MemoryStream nativeOutput = new();
            await nativeSerializer.WriteAsync(report, nativeOutput, new ReportSaveOptions());
            nativeOutput.Position = 0;
            ReportDocument nativeRoundTrip = await nativeSerializer.ReadAsync(nativeOutput, new ReportLoadOptions());
            ContainerObject nativeCard = Assert.IsType<ContainerObject>(nativeRoundTrip.Pages[0].Bands[0].Components[0]);
            Assert.IsType<ContainerObject>(nativeCard.Components.Single(component => component.Name == "Inner"));
        }
    }

    /// <summary>验证 ContainerObject 专有布局事件及报表脚本可从真实 FRX 样本无损导入和写回。</summary>
    [Fact]
    public async Task FrxContainerObjectPreservesLayoutEventsAndScriptText()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-container-events.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());

        ContainerObject container = Assert.IsType<ContainerObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("Card_BeforeLayout", container.ScriptEvents.Single(binding => binding.EventName == "BeforeLayout").Code);
        Assert.Equal("Card_AfterLayout", container.ScriptEvents.Single(binding => binding.EventName == "AfterLayout").Code);
        Assert.Contains("Card_BeforeLayout", report.ScriptCode, StringComparison.Ordinal);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("BeforeLayoutEvent=\"Card_BeforeLayout\"", xml, StringComparison.Ordinal);
        Assert.Contains("AfterLayoutEvent=\"Card_AfterLayout\"", xml, StringComparison.Ordinal);
        Assert.Contains("Card_AfterLayout", xml, StringComparison.Ordinal);

        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        ContainerObject roundTrippedContainer = Assert.IsType<ContainerObject>(roundTripped.Pages[0].Bands[0].Components[0]);
        Assert.Equal(2, roundTrippedContainer.ScriptEvents.Count(binding => binding.EventName is "BeforeLayout" or "AfterLayout"));
    }

    /// <summary>验证 TextObject.Duplicates 的显示、清空、隐藏和同页纵向合并语义及 FRX 双向往返。</summary>
    [Fact]
    public async Task FrxTextObjectDuplicatesAppliesAllCommercialModes()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-text-duplicates.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand dataBand = Assert.Single(report.Pages[0].Bands);
        Assert.Equal(TextDuplicateMode.Show, Assert.IsType<TextObject>(dataBand.Components[0]).Duplicates);
        Assert.Equal(TextDuplicateMode.Clear, Assert.IsType<TextObject>(dataBand.Components[1]).Duplicates);
        Assert.Equal(TextDuplicateMode.Hide, Assert.IsType<TextObject>(dataBand.Components[2]).Duplicates);
        Assert.Equal(TextDuplicateMode.Merge, Assert.IsType<TextObject>(dataBand.Components[3]).Duplicates);

        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Rows",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Value"] = "A" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Value"] = "A" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Value"] = "B" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Value"] = "B" }),
        ]));
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => context.CurrentRow?.Get(expression.Trim('[', ']').Replace("Fields.", string.Empty, StringComparison.OrdinalIgnoreCase)),
        });

        LayoutBand[] rows = Assert.Single(layout.Pages).Bands.Where(band => band.Kind == ReportBandKind.Data).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.Equal(["A", "A", "B", "B"], rows.Select(row => GetText(row, "ShowText")).ToArray());
        Assert.Equal(["A", "", "B", ""], rows.Select(row => GetText(row, "ClearText")).ToArray());
        Assert.Equal([true, false, true, false], rows.Select(row => GetComponent(row, "HideText").IsVisible).ToArray());
        Assert.Equal([true, false, true, false], rows.Select(row => GetComponent(row, "MergeText").IsVisible).ToArray());
        Assert.Equal(20, GetComponent(rows[0], "MergeText").Bounds.Height, precision: 5);
        Assert.Equal(20, GetComponent(rows[2], "MergeText").Bounds.Height, precision: 5);
        // Clear 只移除文字，背景和边框仍随布局对象保留。
        Assert.True(GetComponent(rows[1], "ClearText").IsVisible);
        Assert.Equal("#DCFCE7", GetComponent(rows[1], "ClearText").Background);
        Assert.Equal(ReportBorderLines.All, GetComponent(rows[1], "ClearText").BorderLines);

        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Equal(12, System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-component text-object\"").Count);
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(html, ">A</div>").Count);
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(html, ">B</div>").Count);

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("Duplicates=\"Clear\"", xml, StringComparison.Ordinal);
        Assert.Contains("Duplicates=\"Hide\"", xml, StringComparison.Ordinal);
        Assert.Contains("Duplicates=\"Merge\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.Equal(TextDuplicateMode.Merge, Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components[3]).Duplicates);

        static LayoutComponent GetComponent(LayoutBand band, string name) => band.Components.Single(component => component.SourceName == name);
        static string GetText(LayoutBand band, string name) => Assert.IsType<TextLayoutContent>(GetComponent(band, name).Content).Text;
    }

    /// <summary>验证 TextObject 的零值隐藏、空值替代和自动宽度在混合文本、统一布局及 FRX 往返中生效。</summary>
    [Fact]
    public async Task FrxTextObjectValueDisplayAndAutoWidthApplyAtRuntime()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-text-value-display.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand dataBand = Assert.Single(report.Pages[0].Bands);
        TextObject hideZero = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "HideZeroText"));
        TextObject nullText = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "NullText"));
        TextObject autoWidth = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "AutoWidthText"));
        TextObject hideValue = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "HideValueText"));
        TextObject literal = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "LiteralText"));
        TextObject customMixed = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "CustomMixedText"));
        TextObject customPure = Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "CustomPureText"));
        Assert.True(hideZero.HideZeros);
        Assert.Equal("--", nullText.NullValue);
        Assert.True(autoWidth.AutoWidth);
        Assert.Equal("保密", hideValue.HideValue);
        Assert.False(literal.AllowExpressions);
        Assert.Equal("{,}", customMixed.Brackets);
        Assert.Equal("客户：{Fields.Code}", customMixed.Text);
        Assert.Equal("{,}", customPure.Brackets);
        Assert.Equal("[Fields.State]", customPure.Expression);

        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Rows",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Amount"] = 0m, ["Optional"] = null, ["Code"] = "A-2026-000001", ["State"] = "保密" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Amount"] = 12.5m, ["Optional"] = "已确认", ["Code"] = "B-2", ["State"] = "公开" }),
        ]));
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) =>
            {
                string field = expression.Trim('[', ']');
                int separator = field.LastIndexOf('.');
                return context.CurrentRow?.Get(separator >= 0 ? field[(separator + 1)..] : field);
            },
        });

        LayoutBand[] rows = Assert.Single(layout.Pages).Bands.Where(band => band.Kind == ReportBandKind.Data).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal("金额：", GetText(rows[0], "HideZeroText"));
        Assert.Equal("金额：12.5", GetText(rows[1], "HideZeroText"));
        Assert.Equal("备注：--", GetText(rows[0], "NullText"));
        Assert.Equal("备注：已确认", GetText(rows[1], "NullText"));
        Assert.True(GetComponent(rows[0], "AutoWidthText").Bounds.Width > autoWidth.Width);
        Assert.True(GetComponent(rows[0], "AutoWidthText").Bounds.Width > GetComponent(rows[1], "AutoWidthText").Bounds.Width);
        Assert.Equal("状态：", GetText(rows[0], "HideValueText"));
        Assert.Equal("状态：公开", GetText(rows[1], "HideValueText"));
        Assert.Equal("原样：[Rows.Code]", GetText(rows[0], "LiteralText"));
        Assert.Equal("客户：A-2026-000001", GetText(rows[0], "CustomMixedText"));
        Assert.Equal("保密", GetText(rows[0], "CustomPureText"));
        Assert.Equal("客户：B-2", GetText(rows[1], "CustomMixedText"));
        Assert.Equal("公开", GetText(rows[1], "CustomPureText"));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("HideZeros=\"true\"", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Text=\"金额：[Rows.Amount]\"", xml, StringComparison.Ordinal);
        Assert.Contains("NullValue=\"--\"", xml, StringComparison.Ordinal);
        Assert.Contains("AutoWidth=\"true\"", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HideValue=\"保密\"", xml, StringComparison.Ordinal);
        Assert.Contains("AllowExpressions=\"false\"", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Text=\"客户：{Rows.Code}\"", xml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Rows.State}\"", xml, StringComparison.Ordinal);
        Assert.Contains("Brackets=\"{,}\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.True(Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "HideZeroText")).HideZeros);
        Assert.Equal("--", Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "NullText")).NullValue);
        Assert.True(Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "AutoWidthText")).AutoWidth);
        Assert.Equal("保密", Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "HideValueText")).HideValue);
        Assert.False(Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "LiteralText")).AllowExpressions);
        Assert.Equal("客户：{Fields.Code}", Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "CustomMixedText")).Text);
        Assert.Equal("[Fields.State]", Assert.IsType<TextObject>(roundTripped.Pages[0].Bands[0].Components.Single(component => component.Name == "CustomPureText")).Expression);

        static LayoutComponent GetComponent(LayoutBand band, string name) => band.Components.Single(component => component.SourceName == name);
        static string GetText(LayoutBand band, string name) => Assert.IsType<TextLayoutContent>(GetComponent(band, name).Content).Text;
    }

    /// <summary>验证 CellularTextObject 的继承文本求值、固定/自动格尺寸、统一格阵渲染和模板往返。</summary>
    [Fact]
    public async Task FrxCellularTextObjectBuildsDeterministicCharacterGridAndRoundTrips()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-cellular-text.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand dataBand = Assert.Single(report.Pages[0].Bands);
        CellularTextObject ticket = Assert.IsType<CellularTextObject>(dataBand.Components.Single(component => component.Name == "TicketCode"));
        CellularTextObject automatic = Assert.IsType<CellularTextObject>(dataBand.Components.Single(component => component.Name == "AutoCentered"));
        Assert.Equal(5, ticket.CellWidth, precision: 5);
        Assert.Equal(7.5, ticket.CellHeight, precision: 5);
        Assert.Equal(1, ticket.HorizontalSpacing, precision: 5);
        Assert.Equal(0, automatic.CellWidth);
        Assert.Equal(TextHorizontalAlignment.Center, automatic.HorizontalAlignment);

        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Rows", [new ReportDataRow(new Dictionary<string, object?> { ["Code"] = "A123456789" })]));
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => context.CurrentRow?.Get(expression.Trim('[', ']').Split('.').Last()),
        });
        LayoutBand row = Assert.Single(Assert.Single(layout.Pages).Bands.Where(band => band.Kind == ReportBandKind.Data));
        LayoutComponent ticketLayout = row.Components.Single(component => component.SourceName == "TicketCode");
        Assert.Equal(nameof(CellularTextObject), ticketLayout.ComponentKind);
        TextLayoutContent ticketContent = Assert.IsType<TextLayoutContent>(ticketLayout.Content);
        Assert.True(ticketContent.IsCellular);
        Assert.Equal(10, ticketContent.Cells.Count);
        Assert.Equal("A123456789", string.Concat(ticketContent.Cells.Select(cell => cell.Text)));
        Assert.Equal(5, ticketContent.Cells[0].Bounds.Width, precision: 5);
        Assert.Equal(6, ticketContent.Cells[1].Bounds.Left, precision: 5);
        TextLayoutContent automaticContent = Assert.IsType<TextLayoutContent>(row.Components.Single(component => component.SourceName == "AutoCentered").Content);
        Assert.Contains(automaticContent.Cells, cell => cell.Text == "票");
        Assert.Contains(automaticContent.Cells, cell => cell.Text == "据");
        Assert.True(automaticContent.Cells.First(cell => cell.Text == "票").Bounds.Left > 0);

        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("cellular-text-object", html, StringComparison.Ordinal);
        Assert.True(System.Text.RegularExpressions.Regex.Matches(html, "class=\"cellular-cell\"").Count >= 20);
        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        Assert.True(pdf.Content.Length > 500);
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.True(System.Text.RegularExpressions.Regex.Matches(svg, "class=\"cellular-cell\"").Count >= 20);
        RenderResult png = await new PngReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        Assert.True(png.Content.Length > 500);
        RenderResult xlsx = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using (ZipArchive workbook = new(new MemoryStream(xlsx.Content), ZipArchiveMode.Read))
        {
            using StreamReader worksheetReader = new(workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            string worksheet = await worksheetReader.ReadToEndAsync();
            Assert.Contains(">A</t>", worksheet, StringComparison.Ordinal);
            Assert.Contains(">9<", worksheet, StringComparison.Ordinal);
            // 动态样式索引不能固定为2；按实际字符格引用验证组件字体和双向居中。
            XNamespace sheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XDocument sheetDocument = XDocument.Parse(worksheet);
            using Stream styleStream = workbook.GetEntry("xl/styles.xml")!.Open();
            XElement styleRoot = XDocument.Load(styleStream).Root!;
            XElement[] formats = styleRoot.Element(sheetNamespace + "cellXfs")!.Elements().ToArray();
            XElement[] fonts = styleRoot.Element(sheetNamespace + "fonts")!.Elements().ToArray();
            XElement[] characterCells = sheetDocument.Descendants(sheetNamespace + "c")
                .Where(cell => cell.Element(sheetNamespace + "v") is not null || cell.Descendants(sheetNamespace + "t").Any(text => text.Value.Length > 0)).ToArray();
            Assert.True(characterCells.Length >= 12);
            foreach (XElement cell in characterCells)
            {
                XElement format = formats[int.Parse((string)cell.Attribute("s")!)];
                XElement font = fonts[int.Parse((string)format.Attribute("fontId")!)];
                Assert.Equal("Arial", (string?)font.Element(sheetNamespace + "name")?.Attribute("val"));
                Assert.Equal("10", (string?)font.Element(sheetNamespace + "sz")?.Attribute("val"));
                Assert.Equal("center", (string?)format.Element(sheetNamespace + "alignment")?.Attribute("horizontal"));
                Assert.Equal("center", (string?)format.Element(sheetNamespace + "alignment")?.Attribute("vertical"));
            }
        }
        RenderResult docx = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        using (ZipArchive wordPackage = new(new MemoryStream(docx.Content), ZipArchiveMode.Read))
        {
            XDocument wordDocument = XDocument.Load(wordPackage.GetEntry("word/document.xml")!.Open());
            XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XNamespace wordShape = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
            Assert.Equal(2, wordDocument.Descendants(wordShape + "txbx").Count(textBox => textBox.Descendants(word + "tbl").Any()));
            string editableCellText = string.Concat(wordDocument.Descendants(word + "tbl").Descendants(word + "t").Select(item => item.Value));
            Assert.Contains("A123456789", editableCellText, StringComparison.Ordinal);
            Assert.Contains("票据", editableCellText, StringComparison.Ordinal);
            Assert.Contains(wordDocument.Descendants(word + "tcBorders"), borders => borders.Elements().All(border => border.Attribute(word + "val")?.Value == "single"));
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string xml = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<CellularTextObject", xml, StringComparison.Ordinal);
        Assert.Contains("CellWidth=\"18.9\"", xml, StringComparison.Ordinal);
        Assert.Contains("HorzSpacing=\"3.78\"", xml, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.IsType<CellularTextObject>(roundTripped.Pages[0].Bands[0].Components[0]);

        foreach (IReportTemplateSerializer nativeSerializer in new IReportTemplateSerializer[] { new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer() })
        {
            await using MemoryStream nativeOutput = new();
            await nativeSerializer.WriteAsync(report, nativeOutput, new ReportSaveOptions());
            nativeOutput.Position = 0;
            ReportDocument nativeRoundTrip = await nativeSerializer.ReadAsync(nativeOutput, new ReportLoadOptions());
            Assert.IsType<CellularTextObject>(nativeRoundTrip.Pages[0].Bands[0].Components[0]);
        }
    }

    /// <summary>验证 FastReport ZipCodeObject 的数据绑定、七段矢量、常用导出和三种模板格式往返。</summary>
    [Fact]
    public async Task FrxZipCodeObjectBuildsVectorStrokesAndRoundTrips()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-zipcode-object.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand dataBand = Assert.Single(report.Pages[0].Bands);
        ZipCodeObject bound = Assert.IsType<ZipCodeObject>(dataBand.Components.Single(component => component.Name == "BoundZip"));
        ZipCodeObject fixedValue = Assert.IsType<ZipCodeObject>(dataBand.Components.Single(component => component.Name == "StaticZip"));
        Assert.Equal("[Fields.PostalCode]", bound.Expression);
        Assert.Equal(6, bound.SegmentCount);
        Assert.Equal(5, bound.SegmentWidth, precision: 5);
        Assert.Equal(10, bound.SegmentHeight, precision: 5);
        Assert.Equal(9, bound.Spacing, precision: 5);
        Assert.True(bound.ShowGrid);
        Assert.True(bound.ShowMarkers);
        Assert.Equal("90210", fixedValue.Text);
        Assert.False(fixedValue.ShowGrid);
        Assert.False(fixedValue.ShowMarkers);

        ReportExecutionContext execution = new();
        execution.SetTable(new ReportDataTable("Rows", [new ReportDataRow(new Dictionary<string, object?> { ["PostalCode"] = "123456" })]));
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => context.CurrentRow?.Get(expression.Trim('[', ']').Split('.').Last()),
        });
        LayoutBand row = Assert.Single(Assert.Single(layout.Pages).Bands.Where(band => band.Kind == ReportBandKind.Data));
        LayoutComponent boundLayout = row.Components.Single(component => component.SourceName == "BoundZip");
        ZipCodeLayoutContent boundContent = Assert.IsType<ZipCodeLayoutContent>(boundLayout.Content);
        Assert.Equal(nameof(ZipCodeObject), boundLayout.ComponentKind);
        Assert.Equal("123456", boundContent.Text);
        Assert.Equal(6, boundContent.Segments.Count);
        Assert.Equal(24, boundContent.Strokes.Count(stroke => stroke.Kind == ZipCodeStrokeKind.Grid));
        Assert.Equal(6, boundContent.Strokes.Count(stroke => stroke.Kind == ZipCodeStrokeKind.Marker));
        Assert.Equal(27, boundContent.Strokes.Count(stroke => stroke.Kind == ZipCodeStrokeKind.Digit));
        ZipCodeLayoutContent fixedContent = Assert.IsType<ZipCodeLayoutContent>(row.Components.Single(component => component.SourceName == "StaticZip").Content);
        Assert.Equal("90210", fixedContent.Text);
        Assert.DoesNotContain(fixedContent.Strokes, stroke => stroke.Kind is ZipCodeStrokeKind.Grid or ZipCodeStrokeKind.Marker);

        RenderContext renderContext = new() { LayoutDocument = layout };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(renderContext)).Content);
        Assert.Contains("zipcode-object", html, StringComparison.Ordinal);
        Assert.True(System.Text.RegularExpressions.Regex.Matches(html, "<line class=\"zipcode-").Count >= boundContent.Strokes.Count);
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(renderContext)).Content);
        Assert.Contains("zipcode-digit", svg, StringComparison.Ordinal);
        Assert.Contains("zipcode-marker", svg, StringComparison.Ordinal);
        Assert.True((await new PdfReportExporter().RenderAsync(renderContext)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(renderContext)).Content.Length > 500);

        RenderResult xlsx = await new XlsxReportExporter().RenderAsync(renderContext);
        using (ZipArchive workbook = new(new MemoryStream(xlsx.Content), ZipArchiveMode.Read))
        {
            using StreamReader worksheetReader = new(workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            string worksheet = await worksheetReader.ReadToEndAsync();
            Assert.Contains("<v>1</v>", worksheet, StringComparison.Ordinal);
            Assert.Contains("<v>6</v>", worksheet, StringComparison.Ordinal);
            Assert.True(System.Text.RegularExpressions.Regex.Matches(worksheet, "s=\"2\"").Count >= 6);
        }
        RenderResult docx = await new DocxReportExporter().RenderAsync(renderContext);
        using (ZipArchive wordPackage = new(new MemoryStream(docx.Content), ZipArchiveMode.Read))
        {
            XDocument wordDocument = XDocument.Load(wordPackage.GetEntry("word/document.xml")!.Open());
            XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            string editableText = string.Concat(wordDocument.Descendants(word + "t").Select(item => item.Value));
            Assert.Contains("1 2 3 4 5 6", editableText, StringComparison.Ordinal);
            Assert.Contains("9 0 2 1 0", editableText, StringComparison.Ordinal);
        }

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        string frx = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("<ZipCodeObject", frx, StringComparison.Ordinal);
        Assert.Contains("SegmentWidth=\"18.9\"", frx, StringComparison.Ordinal);
        Assert.Contains("Spacing=\"34.02\"", frx, StringComparison.Ordinal);
        output.Position = 0;
        ReportDocument frxRoundTrip = await serializer.ReadAsync(output, new ReportLoadOptions());
        Assert.IsType<ZipCodeObject>(frxRoundTrip.Pages[0].Bands[0].Components[0]);

        foreach (IReportTemplateSerializer nativeSerializer in new IReportTemplateSerializer[] { new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer() })
        {
            await using MemoryStream nativeOutput = new();
            await nativeSerializer.WriteAsync(report, nativeOutput, new ReportSaveOptions());
            nativeOutput.Position = 0;
            ReportDocument nativeRoundTrip = await nativeSerializer.ReadAsync(nativeOutput, new ReportLoadOptions());
            ZipCodeObject nativeZipCode = Assert.IsType<ZipCodeObject>(nativeRoundTrip.Pages[0].Bands[0].Components[0]);
            Assert.Equal(6, nativeZipCode.SegmentCount);
        }
    }
}

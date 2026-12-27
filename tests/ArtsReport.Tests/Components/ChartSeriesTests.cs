using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.Components;

/// <summary>
/// 验证多系列图表从模板、布局到原生 XLSX 图表的完整数据链路。
/// </summary>
public sealed class ChartSeriesTests
{
    /// <summary>验证布局阶段按同一分类表达式计算多个命名系列，并保留颜色。</summary>
    [Fact]
    public async Task LayoutEvaluatesMultipleNamedChartSeries()
    {
        ReportDocument report = CreateReport();
        ReportExecutionContext execution = await new ReportDataService().ResolveAsync(report);
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        ChartLayoutContent chart = Assert.IsType<ChartLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        Assert.Equal(["销售额", "成本"], chart.Series.Select(series => series.Name));
        Assert.Equal([10d, 20d], chart.Series[0].Points.Select(point => point.Value));
        Assert.Equal([6d, 12d], chart.Series[1].Points.Select(point => point.Value));
        Assert.Equal(["一月", "二月"], chart.Series[1].Points.Select(point => point.Category));
        Assert.Equal("#2da44e", chart.Series[1].Color);
        Assert.Equal("Circle", chart.Series[0].MarkerStyle);
        Assert.Null(chart.Series[0].Kind);
        Assert.Equal(ChartKind.Line, chart.Series[1].Kind);
        Assert.True(chart.ShowLegend);
        Assert.Equal(ChartLegendPosition.Bottom, chart.LegendPosition);
        Assert.Equal("月份", chart.CategoryAxisTitle);
        Assert.Equal("金额", chart.ValueAxisTitle);
        Assert.False(chart.ShowMajorGridLines);
        Assert.True(chart.ShowMinorGridLines);
        Assert.Equal(0, chart.ValueAxisMinimum);
        Assert.Equal(25, chart.ValueAxisMaximum);
        Assert.Equal(5, chart.ValueAxisMajorUnit);
        Assert.Equal(1, chart.ValueAxisMinorUnit);
        Assert.Equal("#,##0.0", chart.ValueAxisNumberFormat);
        Assert.Equal(chart.Series[0].Points.Select(point => point.Value), chart.Points.Select(point => point.Value));
        string html = System.Text.Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("<rect", html, StringComparison.Ordinal);
        Assert.Contains("<polyline", html, StringComparison.Ordinal);
    }

    /// <summary>验证多系列定义写入 FRX 并再次读取后名称、表达式和颜色不丢失。</summary>
    [Fact]
    public async Task FrxRoundTripPreservesChartSeries()
    {
        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream stream = new();
        await serializer.WriteAsync(CreateReport(), stream, new ReportSaveOptions());
        string xml = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Equal(2, XDocument.Parse(xml.TrimStart('\uFEFF')).Descendants("Series").Count());

        stream.Position = 0;
        ReportDocument result = await serializer.ReadAsync(stream, new ReportLoadOptions());
        ChartObject chart = Assert.IsType<ChartObject>(Assert.Single(result.Pages[0].Bands[0].Components));
        Assert.Equal(["销售额", "成本"], chart.Series.Select(series => series.Name));
        Assert.Equal(["[Fields.Sales]", "[Fields.Cost]"], chart.Series.Select(series => series.ValueExpression));
        Assert.Equal(["#0969da", "#2da44e"], chart.Series.Select(series => series.Color));
        Assert.Equal(ChartKind.Line, chart.Series[1].Kind);
        Assert.Equal("Circle", chart.Series[0].MarkerStyle);
        Assert.Equal("Keep", chart.Series[1].FrxOptions["VendorOption"]);
        Assert.True(chart.ShowLegend);
        Assert.Equal(ChartLegendPosition.Bottom, chart.LegendPosition);
        Assert.Equal("月份", chart.CategoryAxisTitle);
        Assert.Equal("金额", chart.ValueAxisTitle);
        Assert.False(chart.ShowMajorGridLines);
        Assert.True(chart.ShowMinorGridLines);
        Assert.Equal(0, chart.ValueAxisMinimum);
        Assert.Equal(25, chart.ValueAxisMaximum);
        Assert.Equal(5, chart.ValueAxisMajorUnit);
        Assert.Equal(1, chart.ValueAxisMinorUnit);
        Assert.Equal("#,##0.0", chart.ValueAxisNumberFormat);
    }

    /// <summary>验证 XLSX 柱状图生成两个原生系列及各自名称、数值和 DrawingML 颜色。</summary>
    [Fact]
    public async Task XlsxExporterWritesMultipleNativeChartSeries()
    {
        ChartLayoutContent chart = new()
        {
            Title = "销售与成本",
            Kind = ChartKind.Bar,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Bottom,
            CategoryAxisTitle = "月份",
            ValueAxisTitle = "金额",
            ShowMajorGridLines = false,
            ShowMinorGridLines = true,
            ValueAxisMinimum = 0,
            ValueAxisMaximum = 25,
            ValueAxisMajorUnit = 5,
            ValueAxisMinorUnit = 1,
            ValueAxisNumberFormat = "#,##0.0",
            Series =
            [
                new ChartLayoutSeries { Name = "销售额", Color = "#0969da", MarkerStyle = "Circle", Points = [new ChartLayoutPoint { Category = "一月", Value = 10 }, new ChartLayoutPoint { Category = "二月", Value = 20 }] },
                new ChartLayoutSeries { Name = "成本", Kind = ChartKind.Line, Color = "#2da44e", Points = [new ChartLayoutPoint { Category = "一月", Value = 6 }, new ChartLayoutPoint { Category = "二月", Value = 12 }] },
            ],
        };
        ReportLayoutPage page = new() { Bands = [new LayoutBand { Components = [new LayoutComponent { Bounds = new LayoutRectangle(0, 0, 100, 55), Content = chart }] }] };
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = new ReportLayoutDocument { Pages = [page] } });

        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream chartStream = archive.GetEntry("xl/charts/chart1_1.xml")!.Open();
        XDocument document = XDocument.Load(chartStream);
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        List<XElement> series = document.Descendants(c + "ser").ToList();
        Assert.Equal(2, series.Count);
        Assert.Single(document.Descendants(c + "barChart"));
        Assert.Single(document.Descendants(c + "lineChart"));
        Assert.Equal(["销售额", "成本"], series.Select(item => item.Element(c + "tx")?.Element(c + "v")?.Value));
        Assert.Equal(["10", "20"], series[0].Descendants(c + "numLit").Descendants(c + "v").Select(item => item.Value));
        Assert.Equal(["6", "12"], series[1].Descendants(c + "numLit").Descendants(c + "v").Select(item => item.Value));
        Assert.Equal(["0969DA", "2DA44E"], series.Select(item => item.Descendants(a + "srgbClr").Single().Attribute("val")?.Value));
        Assert.Equal("circle", series[0].Element(c + "marker")?.Element(c + "symbol")?.Attribute("val")?.Value);
        Assert.Equal("b", Assert.Single(document.Descendants(c + "legendPos")).Attribute("val")?.Value);
        Assert.Equal("月份", document.Descendants(c + "catAx").Descendants(a + "t").Single().Value);
        Assert.Equal("金额", document.Descendants(c + "valAx").Descendants(a + "t").Single().Value);
        Assert.Empty(document.Descendants(c + "valAx").Elements(c + "majorGridlines"));
        XElement valueAxis = Assert.Single(document.Descendants(c + "valAx"));
        Assert.Single(valueAxis.Elements(c + "minorGridlines"));
        Assert.Equal("0", valueAxis.Element(c + "scaling")?.Element(c + "min")?.Attribute("val")?.Value);
        Assert.Equal("25", valueAxis.Element(c + "scaling")?.Element(c + "max")?.Attribute("val")?.Value);
        Assert.Equal("5", valueAxis.Element(c + "majorUnit")?.Attribute("val")?.Value);
        Assert.Equal("1", valueAxis.Element(c + "minorUnit")?.Attribute("val")?.Value);
        Assert.Equal("#,##0.0", valueAxis.Element(c + "numFmt")?.Attribute("formatCode")?.Value);
        Assert.Equal("0", valueAxis.Element(c + "numFmt")?.Attribute("sourceLinked")?.Value);
    }

    /// <summary>验证每个系列可覆盖数据源与分类表达式，并把 FastReport 标记输出为 HTML SVG。</summary>
    [Fact]
    public async Task LayoutEvaluatesPerSeriesDataSourceAndCategoryOverrides()
    {
        ReportDocument report = new()
        {
            DataSources =
            [
                new ReportDataSource { Name = "Sales", Kind = ReportDataSourceKind.Json, Source = "[{\"Month\":\"一月\",\"Amount\":10}]" },
                new ReportDataSource { Name = "Costs", Kind = ReportDataSourceKind.Json, Source = "[{\"Period\":\"Q1\",\"Amount\":6},{\"Period\":\"Q2\",\"Amount\":8}]" },
            ],
            Pages = [new ReportPage { Bands = [new ReportBand { Height = 60, Components = [new ChartObject
            {
                Name = "MixedSources", Width = 100, Height = 55, Kind = ChartKind.Line, DataSourceName = "Sales", CategoryExpression = "[Fields.Month]",
                Series =
                [
                    new ChartSeriesDefinition { Name = "销售", ValueExpression = "[Fields.Amount]", MarkerStyle = "Circle" },
                    new ChartSeriesDefinition { Name = "成本", DataSourceName = "Costs", CategoryExpression = "[Fields.Period]", ValueExpression = "[Fields.Amount]", MarkerStyle = "Diamond" },
                ],
            }] }] }],
        };
        ReportExecutionContext execution = await new ReportDataService().ResolveAsync(report);
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        ChartLayoutContent chart = Assert.IsType<ChartLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(["一月"], chart.Series[0].Points.Select(point => point.Category));
        Assert.Equal(["Q1", "Q2"], chart.Series[1].Points.Select(point => point.Category));
        Assert.Equal([6d, 8d], chart.Series[1].Points.Select(point => point.Value));
        Assert.Equal("Diamond", chart.Series[1].MarkerStyle);
        string html = System.Text.Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("<circle", html, StringComparison.Ordinal);
        Assert.Contains("<polygon", html, StringComparison.Ordinal);
    }

    /// <summary>验证系列覆盖和未知 FRX 商业属性在 JSON/XML 主格式中均可往返。</summary>
    [Theory]
    [InlineData("chart-series.artsreport.json")]
    [InlineData("chart-series.artsreport.xml")]
    public async Task ChartSeriesExtensionsCanRoundTripPrimaryTemplates(string fileName)
    {
        ReportDocument report = CreateReport();
        ReportTemplateService service = new();
        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;

        ReportDocument loaded = await service.LoadAsync(stream, fileName);

        ChartSeriesDefinition series = Assert.IsType<ChartObject>(loaded.Pages[0].Bands[0].Components[0]).Series[1];
        Assert.Equal("Orders", series.DataSourceName);
        Assert.Equal("[Fields.Month]", series.CategoryExpression);
        Assert.Equal(ChartKind.Line, series.Kind);
        Assert.Equal("Keep", series.FrxOptions["VendorOption"]);
    }

    /// <summary>验证独立 SVG 与 PNG 导出器绘制真实多系列折线和数据点，而不是只输出图表标题。</summary>
    [Fact]
    public async Task CommonSvgAndPngExportersRenderChartGeometryAndMarkers()
    {
        ChartLayoutContent chart = new()
        {
            Title = "趋势", Kind = ChartKind.Bar,
            Series =
            [
                new ChartLayoutSeries { Name = "销售", Color = "#0969da", Points = [new ChartLayoutPoint { Category = "Q1", Value = 10 }, new ChartLayoutPoint { Category = "Q2", Value = 20 }] },
                new ChartLayoutSeries { Name = "成本", Kind = ChartKind.Line, Color = "#2da44e", MarkerStyle = "Diamond", Points = [new ChartLayoutPoint { Category = "Q1", Value = 6 }, new ChartLayoutPoint { Category = "Q2", Value = 12 }] },
            ],
        };
        LayoutComponent component = new() { Bounds = new LayoutRectangle(10, 10, 100, 55), Content = chart };
        ReportLayoutDocument layout = new() { Pages = [new ReportLayoutPage { Width = 140, Height = 90, Bands = [new LayoutBand { Components = [component] }] }] };

        string svg = System.Text.Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("class=\"report-chart\"", svg, StringComparison.Ordinal);
        Assert.Contains("<polyline", svg, StringComparison.Ordinal);
        Assert.Contains("<polygon", svg, StringComparison.Ordinal);

        RenderResult png = await new PngReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        using SKBitmap bitmap = SKBitmap.Decode(png.Content);
        int coloredPixels = 0;
        for (int y = 0; y < bitmap.Height; y += 2) for (int x = 0; x < bitmap.Width; x += 2)
        {
            SKColor pixel = bitmap.GetPixel(x, y);
            if ((pixel.Blue > pixel.Red * 1.2 && pixel.Blue > pixel.Green * 1.05) || (pixel.Green > pixel.Red * 1.2 && pixel.Green > pixel.Blue * .8)) coloredPixels++;
        }
        Assert.True(coloredPixels > 10, $"PNG 中未检测到足够的图表系列像素：{coloredPixels}");
    }

    private static ReportDocument CreateReport()
    {
        return new ReportDocument
        {
            Name = "多系列图表",
            DataSources = [new ReportDataSource { Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[{\"Month\":\"一月\",\"Sales\":10,\"Cost\":6},{\"Month\":\"二月\",\"Sales\":20,\"Cost\":12}]" }],
            Pages = [new ReportPage { Bands = [new ReportBand { Name = "ReportTitle1", Kind = ReportBandKind.ReportTitle, Height = 60, Components = [new ChartObject { Name = "Chart1", Width = 100, Height = 55, Title = "销售与成本", Kind = ChartKind.Bar, DataSourceName = "Orders", CategoryExpression = "[Fields.Month]", ShowLegend = true, LegendPosition = ChartLegendPosition.Bottom, CategoryAxisTitle = "月份", ValueAxisTitle = "金额", ShowMajorGridLines = false, ShowMinorGridLines = true, ValueAxisMinimum = 0, ValueAxisMaximum = 25, ValueAxisMajorUnit = 5, ValueAxisMinorUnit = 1, ValueAxisNumberFormat = "#,##0.0", Series = [new ChartSeriesDefinition { Name = "销售额", ValueExpression = "[Fields.Sales]", Color = "#0969da", MarkerStyle = "Circle" }, new ChartSeriesDefinition { Name = "成本", Kind = ChartKind.Line, DataSourceName = "Orders", CategoryExpression = "[Fields.Month]", ValueExpression = "[Fields.Cost]", Color = "#2da44e", FrxOptions = new Dictionary<string, string> { ["VendorOption"] = "Keep" } }] }] }] }],
        };
    }
}

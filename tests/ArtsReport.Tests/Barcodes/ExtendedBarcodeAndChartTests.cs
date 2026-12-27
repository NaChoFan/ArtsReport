using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Barcodes;

/// <summary>
/// 验证扩展条码（EAN-8、UPC-A、ITF、Codabar、Code93、QR V1-10 四级纠错、vCard 3.0/4.0）与扩展商业图表类型。
/// </summary>
public sealed class ExtendedBarcodeAndChartTests
{
    /// <summary>验证 EAN-8、UPC-A、ITF、Codabar 和 Code93 均能正确编码并输出到 HTML 与 PDF。</summary>
    [Theory]
    [InlineData(BarcodeKind.Ean8, "9638507", 67)]
    [InlineData(BarcodeKind.Ean8, "96385074", 67)]
    [InlineData(BarcodeKind.UpcA, "03600029145", 95)]
    [InlineData(BarcodeKind.UpcA, "036000291452", 95)]
    [InlineData(BarcodeKind.Interleaved2Of5, "123456", 62)]
    [InlineData(BarcodeKind.Codabar, "A12345B", 82)]
    [InlineData(BarcodeKind.Code93, "CODE93", 91)]
    public async Task ExtendedLinearBarcodesGenerateValidModulesAndRender(BarcodeKind kind, string value, int minModules)
    {
        ReportDocument report = new()
        {
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 30,
                            Components = [new BarcodeObject { Kind = kind, Value = value, Width = 60, Height = 20 }],
                        },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        BarcodeLayoutContent? content = layout.Pages[0].Bands[0].Components[0].Content as BarcodeLayoutContent;
        Assert.NotNull(content);
        Assert.Null(content.DiagnosticMessage);
        Assert.True(content.Modules.Count >= minModules);

        RenderResult html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Html });
        Assert.Contains("<svg", Encoding.UTF8.GetString(html.Content), StringComparison.Ordinal);

        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.True(pdf.Content.Length > 400);
    }

    /// <summary>验证 EAN-8 与 UPC-A 拒绝错误校验位。</summary>
    [Fact]
    public async Task Ean8AndUpcARejectInvalidCheckDigits()
    {
        ReportDocument report = new()
        {
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 40,
                            Components =
                            [
                                new BarcodeObject { Name = "BadEan8", Kind = BarcodeKind.Ean8, Value = "96385070", Width = 40, Height = 15 },
                                new BarcodeObject { Name = "BadUpcA", Kind = BarcodeKind.UpcA, Value = "036000291459", Top = 18, Width = 40, Height = 15 },
                            ],
                        },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        BarcodeLayoutContent ean8 = (BarcodeLayoutContent)layout.Pages[0].Bands[0].Components[0].Content!;
        BarcodeLayoutContent upca = (BarcodeLayoutContent)layout.Pages[0].Bands[0].Components[1].Content!;
        Assert.NotNull(ean8.DiagnosticMessage);
        Assert.Empty(ean8.Modules);
        Assert.NotNull(upca.DiagnosticMessage);
        Assert.Empty(upca.Modules);
    }

    /// <summary>验证 vCard 3.0/4.0 载荷构建与 QR Code Version 1-10 多级纠错编码。</summary>
    [Theory]
    [InlineData(VCardVersion.V30, QrErrorCorrectionLevel.Low)]
    [InlineData(VCardVersion.V40, QrErrorCorrectionLevel.Medium)]
    [InlineData(VCardVersion.V40, QrErrorCorrectionLevel.Quartile)]
    [InlineData(VCardVersion.V40, QrErrorCorrectionLevel.High)]
    public async Task VCardQrCodeSupportsAllErrorCorrectionLevelsAndLongPayload(VCardVersion version, QrErrorCorrectionLevel ecLevel)
    {
        string payload = new VCardPayloadBuilder
        {
            Version = version,
            LastName = "Zhang",
            FirstName = "San",
            Organization = "FunnyArts;Tech,Inc",
            Title = "Chief Architect",
            Phone = "+86-13800138000",
            Email = "zhangsan@example.com",
            Url = "https://artsreport.example.com",
            City = "Hangzhou",
            Country = "China",
        }.Build();

        Assert.Contains(version == VCardVersion.V30 ? "VERSION:3.0" : "VERSION:4.0", payload, StringComparison.Ordinal);
        Assert.Contains("FunnyArts\\;Tech\\,Inc", payload, StringComparison.Ordinal);

        ReportDocument report = new()
        {
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 40,
                            Components = [new BarcodeObject { Kind = BarcodeKind.QrCode, QrErrorCorrection = ecLevel, Value = payload, Width = 35, Height = 35 }],
                        },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        BarcodeLayoutContent qr = (BarcodeLayoutContent)layout.Pages[0].Bands[0].Components[0].Content!;
        Assert.Null(qr.DiagnosticMessage);
        Assert.True(qr.MatrixSize >= 41);
        Assert.Equal(qr.MatrixSize * qr.MatrixSize, qr.Modules.Count);
    }

    /// <summary>验证新增 5 种商业图表在 HTML、SVG、PNG、PDF 和 FRX 往返中全部工作。</summary>
    [Theory]
    [InlineData(ChartKind.Area)]
    [InlineData(ChartKind.StackedBar)]
    [InlineData(ChartKind.Doughnut)]
    [InlineData(ChartKind.Radar)]
    [InlineData(ChartKind.HorizontalBar)]
    public async Task ExtendedChartKindsRenderAcrossAllFormatsAndRoundTrip(ChartKind chartKind)
    {
        ReportDocument report = new()
        {
            Name = $"Chart_{chartKind}",
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 80,
                            Components =
                            [
                                new ChartObject
                                {
                                    Name = "Chart1",
                                    Title = $"销售趋势-{chartKind}",
                                    Kind = chartKind,
                                    DataSourceName = "Metrics",
                                    CategoryExpression = "[Fields.Label]",
                                    ValueExpression = "[Fields.Val1]",
                                    Series =
                                    [
                                        new ChartSeriesDefinition { Name = "S1", CategoryExpression = "[Fields.Label]", ValueExpression = "[Fields.Val1]" },
                                        new ChartSeriesDefinition { Name = "S2", CategoryExpression = "[Fields.Label]", ValueExpression = "[Fields.Val2]" },
                                    ],
                                    Width = 120,
                                    Height = 70,
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Metrics",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Label"] = "Q1", ["Val1"] = 30.0, ["Val2"] = 20.0 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Label"] = "Q2", ["Val1"] = 50.0, ["Val2"] = 35.0 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Label"] = "Q3", ["Val1"] = 40.0, ["Val2"] = 45.0 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Label"] = "Q4", ["Val1"] = 70.0, ["Val2"] = 30.0 }),
        ]));

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
        });

        RenderResult html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Html });
        Assert.Contains("<svg", Encoding.UTF8.GetString(html.Content), StringComparison.Ordinal);

        RenderResult svg = await new SvgReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Svg });
        Assert.Contains("report-chart", Encoding.UTF8.GetString(svg.Content), StringComparison.Ordinal);

        RenderResult png = await new PngReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Png });
        Assert.True(png.Content.Length > 200);

        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.True(pdf.Content.Length > 400);

        // 验证 JSON / XML / FRX 往返保留图表类型。
        ReportTemplateService templateService = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        foreach (string file in new[] { "c.artsreport.json", "c.artsreport.xml", "c.frx" })
        {
            using MemoryStream ms = new();
            await templateService.SaveAsync(ms, file, report);
            ms.Position = 0;
            ReportDocument reloaded = await templateService.LoadAsync(ms, file);
            ChartObject loadedChart = Assert.IsType<ChartObject>(reloaded.Pages[0].Bands[0].Components[0]);
            Assert.Equal(chartKind, loadedChart.Kind);
        }
    }
}

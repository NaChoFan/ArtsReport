using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>
/// 验证 ODS 扩展绘图层：图表、邮编矢量笔画以及显式启用重叠文本框选项。
/// </summary>
public sealed class OdsExtendedDrawingTests
{
    /// <summary>验证 ODS 将含数据图表导出为原生图片框并将图像登记到 manifest。</summary>
    [Fact]
    public async Task OdsExportsChartAsEmbeddedImageDrawingAndEmptyChartAsTextBox()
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
                            Height = 90,
                            Components =
                            [
                                new ChartObject
                                {
                                    Name = "SalesChart",
                                    Title = "季度趋势",
                                    Kind = ChartKind.StackedBar,
                                    DataSourceName = "Metrics",
                                    CategoryExpression = "[Fields.Label]",
                                    ValueExpression = "[Fields.Val]",
                                    Left = 5,
                                    Top = 5,
                                    Width = 80,
                                    Height = 40,
                                },
                                new ChartObject
                                {
                                    Name = "EmptyChart",
                                    Title = "空图表",
                                    Left = 5,
                                    Top = 50,
                                    Width = 60,
                                    Height = 25,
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
            new ReportDataRow(new Dictionary<string, object?> { ["Label"] = "Q1", ["Val"] = 12.0 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Label"] = "Q2", ["Val"] = 28.0 }),
        ]));

        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });
        RenderResult result = await new OdsReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Ods });

        using MemoryStream ms = new(result.Content);
        using ZipArchive archive = new(ms, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("Pictures/Image1.png"));
        XDocument contentXml = XDocument.Load(archive.GetEntry("content.xml")!.Open());
        XDocument manifestXml = XDocument.Load(archive.GetEntry("META-INF/manifest.xml")!.Open());

        Assert.Contains(contentXml.Descendants(), e => e.Name.LocalName == "frame" && e.Attribute(XName.Get("name", "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"))?.Value == "Chart1_1");
        Assert.Contains(contentXml.Descendants(), e => e.Name.LocalName == "text-box" && e.Value.Contains("空图表", StringComparison.Ordinal));
        Assert.Contains(manifestXml.Descendants(), e => e.Name.LocalName == "file-entry" && e.Attribute(XName.Get("full-path", "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"))?.Value == "Pictures/Image1.png");
    }

    /// <summary>验证 ODS 将邮编组件导出为原生矢量线段群组。</summary>
    [Fact]
    public async Task OdsExportsZipCodeAsNativeVectorLineGroup()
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
                            Height = 25,
                            Components = [new ZipCodeObject { Name = "Zip1", Text = "310000", Left = 10, Top = 5, Width = 60, Height = 12 }],
                        },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        RenderResult result = await new OdsReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Ods });

        using MemoryStream ms = new(result.Content);
        using ZipArchive archive = new(ms, ZipArchiveMode.Read);
        XDocument contentXml = XDocument.Load(archive.GetEntry("content.xml")!.Open());
        XElement? group = contentXml.Descendants().FirstOrDefault(e => e.Name.LocalName == "g"
            && e.Attribute(XName.Get("name", "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"))?.Value == "ZipCode1_1");
        Assert.NotNull(group);
        Assert.True(group.Elements().Count(e => e.Name.LocalName == "line") > 10);
    }

    /// <summary>验证 AllowOverlappingTextBoxes 默认关闭保持报错，开启后自动把重叠文本转为原生文本框。</summary>
    [Fact]
    public async Task OdsAllowOverlappingTextBoxesConvertsOverlappingTextOnlyWhenEnabled()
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
                            Components =
                            [
                                new TextObject { Name = "BaseText", Text = "底层内容", Left = 5, Top = 5, Width = 40, Height = 10 },
                                new TextObject { Name = "OverlayText", Text = "叠加标签", Left = 15, Top = 7, Width = 30, Height = 8 },
                            ],
                        },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        OdsReportExporter exporter = new();

        await Assert.ThrowsAsync<ReportRenderingException>(() => exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Ods,
        }));

        RenderResult result = await exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Ods,
            FormatOptions = new OdsExportOptions { AllowOverlappingTextBoxes = true },
        });

        using MemoryStream ms = new(result.Content);
        using ZipArchive archive = new(ms, ZipArchiveMode.Read);
        XDocument contentXml = XDocument.Load(archive.GetEntry("content.xml")!.Open());
        Assert.Contains(contentXml.Descendants(), e => e.Name.LocalName == "text-box" && e.Value.Contains("叠加标签", StringComparison.Ordinal));
    }
}

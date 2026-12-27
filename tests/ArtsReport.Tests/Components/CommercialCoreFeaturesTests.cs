using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>
/// 验证对标 FastReport 商业版的核心版式与模型特性：水印、Data/Column 头尾带、Totals、DoublePass、无限高度、超链接/书签/大纲及三格式往返。
/// </summary>
public sealed class CommercialCoreFeaturesTests
{
    /// <summary>验证页面水印支持表达式求值并同时输出到 HTML 和矢量 PDF。</summary>
    [Fact]
    public async Task WatermarkEvaluatesExpressionAndRendersToHtmlAndPdf()
    {
        ReportDocument report = new()
        {
            Name = "WatermarkTest",
            Parameters = [new ReportParameter { Name = "Tag", DataType = "String", DefaultValue = "机密文件" }],
            Pages =
            [
                new ReportPage
                {
                    Watermark = new ReportWatermark
                    {
                        Enabled = true,
                        Text = "内部资料-[Parameters.Tag]",
                        FontSize = 48,
                        TextColor = "#40FF0000",
                        TextRotation = WatermarkTextRotation.ForwardDiagonal,
                        ShowTextOnTop = true,
                    },
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 15,
                            Components = [new TextObject { Text = "正文标题", Width = 60, Height = 10 }],
                        },
                    ],
                },
            ],
        };

        ReportExecutionContext context = new() { Parameters = ReportParameterBag.FromDefinitions(report.Parameters) };
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });

        Assert.Single(layout.Pages);
        Assert.NotNull(layout.Pages[0].Watermark);
        Assert.Equal("内部资料-机密文件", layout.Pages[0].Watermark!.Text);

        RenderResult html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Html });
        string htmlText = Encoding.UTF8.GetString(html.Content);
        Assert.Contains("report-watermark", htmlText, StringComparison.Ordinal);
        Assert.Contains("内部资料-机密文件", htmlText, StringComparison.Ordinal);
        Assert.Contains("-45deg", htmlText, StringComparison.Ordinal);

        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.True(pdf.Content.Length > 500);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf.Content, 0, 5), StringComparison.Ordinal);
    }

    /// <summary>验证 DataHeader/DataFooter 与 ColumnHeader/ColumnFooter 的布局顺序、跨页重复和页级范围。</summary>
    [Fact]
    public async Task DataAndColumnHeadersFootersLayoutCorrectlyAcrossPages()
    {
        ReportDocument report = new()
        {
            Pages =
            [
                new ReportPage
                {
                    Settings = new PageSettings { Width = 210, Height = 100, TopMargin = 10, BottomMargin = 10 },
                    Bands =
                    [
                        new ReportBand
                        {
                            Name = "ColHeader",
                            Kind = ReportBandKind.ColumnHeader,
                            Height = 10,
                            Components = [new TextObject { Text = "列标题", Width = 50, Height = 8 }],
                        },
                        new ReportBand
                        {
                            Name = "DataHeader1",
                            Kind = ReportBandKind.DataHeader,
                            Height = 10,
                            Components = [new TextObject { Text = "数据段开头", Width = 50, Height = 8 }],
                        },
                        new ReportBand
                        {
                            Name = "Data1",
                            Kind = ReportBandKind.Data,
                            DataSourceName = "Items",
                            Height = 25,
                            Components = [new TextObject { Text = "[Fields.Name]", Width = 50, Height = 10 }],
                        },
                        new ReportBand
                        {
                            Name = "DataFooter1",
                            Kind = ReportBandKind.DataFooter,
                            Height = 10,
                            Components = [new TextObject { Text = "数据段结尾", Width = 50, Height = 8 }],
                        },
                        new ReportBand
                        {
                            Name = "ColFooter",
                            Kind = ReportBandKind.ColumnFooter,
                            Height = 10,
                            Components = [new TextObject { Text = "页栏尾", Width = 50, Height = 8 }],
                        },
                    ],
                },
            ],
        };

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Items",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "R1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "R2" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "R3" }),
        ]));

        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });

        Assert.True(layout.Pages.Count >= 2);
        Assert.All(layout.Pages, page =>
        {
            Assert.Contains(page.Bands, b => b.Kind == ReportBandKind.ColumnHeader);
            Assert.Contains(page.Bands, b => b.Kind == ReportBandKind.ColumnFooter);
        });
        Assert.Contains(layout.Pages[0].Bands, b => b.Kind == ReportBandKind.DataHeader);
        Assert.Contains(layout.Pages[^1].Bands, b => b.Kind == ReportBandKind.DataFooter);
    }

    /// <summary>验证声明式 Totals 支持条件累计、多种聚合及按打印带重置。</summary>
    [Fact]
    public async Task DeclarativeTotalsComputeSumAvgCountDistinctAndResetAfterPrint()
    {
        ReportDocument report = new()
        {
            Totals =
            [
                new ReportTotal { Name = "GroupSum", TotalType = ReportTotalKind.Sum, Expression = "[Fields.Amount]", EvaluatorBandName = "Data1", PrintOnBandName = "GroupFooter1", ResetAfterPrint = true },
                new ReportTotal { Name = "HighCount", TotalType = ReportTotalKind.Count, EvaluatorBandName = "Data1", Condition = "[Fields.Amount] >= 20", ResetAfterPrint = false },
                new ReportTotal { Name = "CatCount", TotalType = ReportTotalKind.CountDistinct, Expression = "[Fields.Category]", EvaluatorBandName = "Data1", ResetAfterPrint = false },
                new ReportTotal { Name = "MaxAmount", TotalType = ReportTotalKind.Max, Expression = "[Fields.Amount]", EvaluatorBandName = "Data1", ResetAfterPrint = false },
            ],
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand { Name = "GroupHeader1", Kind = ReportBandKind.GroupHeader, GroupExpression = "[Fields.Category]", Height = 10 },
                        new ReportBand { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Sales", Height = 10 },
                        new ReportBand
                        {
                            Name = "GroupFooter1",
                            Kind = ReportBandKind.GroupFooter,
                            GroupHeaderName = "GroupHeader1",
                            Height = 10,
                            Components = [new TextObject { Name = "GroupTotalText", Text = "G=[Totals.GroupSum]", Width = 50, Height = 8 }],
                        },
                        new ReportBand
                        {
                            Name = "Summary1",
                            Kind = ReportBandKind.ReportSummary,
                            Height = 12,
                            Components = [new TextObject { Name = "SummaryText", Text = "H=[Totals.HighCount];D=[Totals.CatCount];M=[Totals.MaxAmount]", Width = 120, Height = 8 }],
                        },
                    ],
                },
            ],
        };

        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("Sales",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Amount"] = 10m }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "A", ["Amount"] = 25m }),
            new ReportDataRow(new Dictionary<string, object?> { ["Category"] = "B", ["Amount"] = 40m }),
        ]));

        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });

        List<string> texts = layout.Pages
            .SelectMany(p => p.Bands)
            .SelectMany(b => b.Components)
            .Select(c => (c.Content as TextLayoutContent)?.Text)
            .Where(t => !string.IsNullOrEmpty(t))
            .Select(t => t!)
            .ToList();

        Assert.Contains("G=35", texts);
        Assert.Contains("G=40", texts);
        Assert.Contains("H=2;D=2;M=40", texts);
    }

    /// <summary>验证 DoublePass 双遍渲染正确切换 FirstPass/FinalPass 并填充总页数。</summary>
    [Fact]
    public async Task DoublePassTogglesPassFlagsAndPopulatesTotalPages()
    {
        List<(bool First, bool Final)> observed = [];
        ReportDocument report = new()
        {
            DoublePass = true,
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 12,
                            Components = [new TextObject { Text = "Final=[FinalPass];Total=[TotalPages]", Width = 80, Height = 8 }],
                        },
                    ],
                },
            ],
        };

        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = new ReportExecutionContext(),
            EvaluateExpression = (expr, ctx) =>
            {
                observed.Add((ctx.IsFirstPass, ctx.IsFinalPass));
                return evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx });
            },
        });

        Assert.Contains(observed, item => item.First && !item.Final);
        Assert.Contains(observed, item => !item.First && item.Final);
        TextLayoutContent? text = layout.Pages[0].Bands[0].Components[0].Content as TextLayoutContent;
        Assert.Equal("Final=True;Total=1", text?.Text);
    }

    /// <summary>验证 UnlimitedHeight 无限高度模式不拆页并自动扩展物理页面高度。</summary>
    [Fact]
    public async Task UnlimitedHeightExpandsPageWithoutSplitting()
    {
        ReportDocument report = new()
        {
            Pages =
            [
                new ReportPage
                {
                    Settings = new PageSettings { Width = 80, Height = 50, TopMargin = 5, BottomMargin = 5, UnlimitedHeight = true },
                    Bands =
                    [
                        new ReportBand { Kind = ReportBandKind.Data, RowCount = 10, Height = 12 },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        Assert.Single(layout.Pages);
        Assert.True(layout.Pages[0].Height >= 130);
    }

    /// <summary>验证超链接安全过滤、书签锚点、大纲树收集及 JSON/XML/FRX 三格式往返一致。</summary>
    [Fact]
    public async Task HyperlinkBookmarkOutlineAndThreeFormatRoundTripWork()
    {
        ReportDocument original = new()
        {
            Name = "InteractiveReport",
            DoublePass = true,
            Totals = [new ReportTotal { Name = "SumAmt", TotalType = ReportTotalKind.Sum, Expression = "[Fields.Amt]", EvaluatorBandName = "Data1", PrintOnBandName = "Summary1" }],
            Pages =
            [
                new ReportPage
                {
                    Name = "Page1",
                    Settings = new PageSettings { UnlimitedHeight = true, MirrorMargins = true, Duplex = PageDuplex.Vertical },
                    OutlineExpression = "\"首页大纲\"",
                    Watermark = new ReportWatermark { Enabled = true, Text = "SAMPLE", TextRotation = WatermarkTextRotation.BackwardDiagonal },
                    Bands =
                    [
                        new ReportBand
                        {
                            Name = "Title1",
                            Kind = ReportBandKind.ReportTitle,
                            Height = 20,
                            Components =
                            [
                                new TextObject
                                {
                                    Name = "SafeLink",
                                    Text = "官网",
                                    Width = 40,
                                    Height = 8,
                                    Bookmark = "sec-1",
                                    OutlineExpression = "\"第一节\"",
                                    Hyperlink = new ReportHyperlink { Kind = ReportHyperlinkKind.Url, Value = "https://example.com", OpenLinkInNewTab = true },
                                },
                                new TextObject
                                {
                                    Name = "UnsafeLink",
                                    Text = "危险链接",
                                    Top = 10,
                                    Width = 40,
                                    Height = 8,
                                    Exportable = false,
                                    Hyperlink = new ReportHyperlink { Kind = ReportHyperlinkKind.Url, Value = "javascript:alert(1)" },
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        // 验证布局与 HTML 渲染（安全过滤 javascript: 协议 + 大纲收集）。
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(original, new ReportLayoutOptions
        {
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });
        Assert.Single(layout.Outlines);
        Assert.Equal("首页大纲", layout.Outlines[0].Text);
        Assert.Single(layout.Outlines[0].Children);
        Assert.Equal("第一节", layout.Outlines[0].Children[0].Text);

        RenderResult html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Html });
        string htmlText = Encoding.UTF8.GetString(html.Content);
        Assert.Contains("id=\"bookmark-sec-1\"", htmlText, StringComparison.Ordinal);
        Assert.Contains("href=\"https://example.com/\"", htmlText, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:alert", htmlText, StringComparison.Ordinal);

        // 验证 JSON / XML / FRX 三格式无损往返。
        ReportTemplateService templateService = new(
        [
            new JsonReportTemplateSerializer(),
            new XmlReportTemplateSerializer(),
            new FrxReportTemplateSerializer(),
        ]);

        foreach (string fileName in new[] { "test.artsreport.json", "test.artsreport.xml", "test.frx" })
        {
            using MemoryStream stream = new();
            await templateService.SaveAsync(stream, fileName, original);
            stream.Position = 0;
            ReportDocument loaded = await templateService.LoadAsync(stream, fileName);

            Assert.True(loaded.DoublePass);
            Assert.Single(loaded.Totals);
            Assert.Equal("SumAmt", loaded.Totals[0].Name);
            Assert.True(loaded.Pages[0].Settings.UnlimitedHeight);
            Assert.True(loaded.Pages[0].Settings.MirrorMargins);
            Assert.NotNull(loaded.Pages[0].Watermark);
            Assert.Equal("SAMPLE", loaded.Pages[0].Watermark!.Text);
            Assert.Equal("sec-1", loaded.Pages[0].Bands[0].Components[0].Bookmark);
            Assert.Equal(ReportHyperlinkKind.Url, loaded.Pages[0].Bands[0].Components[0].Hyperlink?.Kind);
            Assert.False(loaded.Pages[0].Bands[0].Components[1].Exportable);
        }
    }
}

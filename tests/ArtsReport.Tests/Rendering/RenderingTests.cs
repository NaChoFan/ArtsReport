using ArtsReport.Tests.Fixtures;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Rendering;

/// <summary>
/// 包含报表渲染测试。
/// </summary>
public sealed class RenderingTests
{
    /// <summary>普通文本行距由布局字号倍率决定，不能被字体回退后不同的FontSpacing改变。</summary>
    [Theory]
    [InlineData(0, 14.4f)]
    [InlineData(1, 12f)]
    [InlineData(1.5, 18f)]
    public void PdfTextLineAdvanceMatchesLayout(double factor, float expected)
    {
        LayoutComponent component = new() { FontSize = 12, Content = new TextLayoutContent { LineHeight = factor } };
        Assert.Equal(expected, SkiaPdfWriter.GetLineAdvance(component, 13));
        Assert.Equal(expected, SkiaPdfWriter.GetLineAdvance(component, 22));
    }

    /// <summary>表格与分格字符继续使用字体度量，不把普通文本行高策略套到其他内容。</summary>
    [Fact]
    public void PdfNonTextLineAdvanceKeepsFontMetrics()
    {
        Assert.Equal(17, SkiaPdfWriter.GetLineAdvance(new() { Content = new TableLayoutContent() }, 17));
        Assert.Equal(19, SkiaPdfWriter.GetLineAdvance(new() { Content = new TextLayoutContent { IsCellular = true } }, 19));
    }

    /// <summary>不可表示的行高必须明确拒绝，不能将Infinity写入绘图坐标。</summary>
    [Fact]
    public void PdfRejectsInfiniteLineHeight()
    {
        Assert.Throws<InvalidOperationException>(() => SkiaPdfWriter.GetLineAdvance(
            new() { Content = new TextLayoutContent { LineHeight = double.PositiveInfinity } }, 12));
    }

    /// <summary>
    /// 验证 HTML 渲染器可以输出页面结构。
    /// </summary>
    [Fact]
    public async Task HtmlRendererOutputsPageMarkup()
    {
        ReportLayoutDocument layout = await CreateLayoutAsync();
        RenderResult result = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.Equal("text/html; charset=utf-8", result.ContentType);
        Assert.Contains("report-page", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证 PDF 导出器可以输出 PDF 文件头。
    /// </summary>
    [Fact]
    public async Task PdfExporterOutputsPdfHeader()
    {
        ReportLayoutDocument layout = await CreateLayoutAsync();
        RenderResult result = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        string header = Encoding.ASCII.GetString(result.Content, 0, 8);

        Assert.Equal("application/pdf", result.ContentType);
        Assert.StartsWith("%PDF-1.", header, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证命名样式、中文文本和真实图片能够进入高保真 PDF 布局与输出。
    /// </summary>
    [Fact]
    public async Task PdfExporterRendersUnicodeStylesAndImages()
    {
        const string pixelPng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        ReportDocument report = new()
        {
            Styles = [new ReportStyle { Name = "中文标题", FontFamily = "Microsoft YaHei", FontSize = 16, Foreground = "#2244aa", Background = "#eeeeee", Bold = true }],
            Pages = [new ReportPage { Bands = [new ReportBand { Height = 30, Components = [new TextObject { Name = "Title", Text = "中文高保真报表", Width = 80, Height = 12, StyleName = "中文标题", HorizontalAlignment = TextHorizontalAlignment.Center }, new PictureObject { Name = "Logo", Left = 85, Width = 20, Height = 20, Source = pixelPng, SizeMode = PictureSizeMode.Stretch }] }] }],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutComponent title = layout.Pages[0].Bands[0].Components[0];
        Assert.Equal("Microsoft YaHei", title.FontFamily);
        Assert.Equal(16, title.FontSize);
        Assert.Equal("#2244aa", title.Foreground);
        Assert.True(title.Bold);

        RenderResult result = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.StartsWith("%PDF-1.", Encoding.ASCII.GetString(result.Content, 0, 8), StringComparison.Ordinal);
        Assert.True(result.Content.Length > 1_000);
    }

    /// <summary>验证 PDF 写入文档信息、PDF/A-2b 输出意图及可配置的高保真栅格参数。</summary>
    [Fact]
    public async Task PdfExporterWritesMetadataAndPdfAOutputIntent()
    {
        ReportLayoutDocument layout = await CreateLayoutAsync();
        PdfReportExporter exporter = new()
        {
            Options = new PdfExportOptions
            {
                PdfA = true,
                RasterDpi = 240,
                EncodingQuality = 92,
                Producer = "ArtsReport PDF Engine",
                Creation = new DateTime(2026, 9, 1, 8, 30, 0, DateTimeKind.Utc),
            },
        };
        RenderResult result = await exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Pdf,
            Title = "Annual Sales Report",
            Author = "FunnyArts Team",
            Subject = "Metadata regression",
            Keywords = "sales,annual,archive",
            Creator = "FastReport Compatible Designer",
        });

        string pdf = Encoding.Latin1.GetString(result.Content);
        Assert.Contains("Annual Sales Report", pdf, StringComparison.Ordinal);
        Assert.Contains("FunnyArts Team", pdf, StringComparison.Ordinal);
        Assert.Contains("ArtsReport PDF Engine", pdf, StringComparison.Ordinal);
        Assert.Contains("/OutputIntents", pdf, StringComparison.Ordinal);
        Assert.Contains("pdfaid:part", pdf, StringComparison.Ordinal);
        Assert.True(result.Content.Length > 2_000);
    }

    /// <summary>验证单次 RenderContext 的 PDF 选项优先于共享导出器默认值，保证并发请求无需修改实例状态。</summary>
    [Fact]
    public async Task PdfPerRequestOptionsOverrideExporterDefaults()
    {
        ReportLayoutDocument layout = await CreateLayoutAsync();
        PdfReportExporter exporter = new() { Options = new PdfExportOptions { Producer = "Shared Default", PdfA = false } };
        RenderResult result = await exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Title = "Per Request",
            Format = RenderFormat.Pdf,
            FormatOptions = new PdfExportOptions { Producer = "Request Scoped", PdfA = true },
        });

        string pdf = Encoding.Latin1.GetString(result.Content);
        Assert.Contains("Request Scoped", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("Shared Default", pdf, StringComparison.Ordinal);
        Assert.Contains("/OutputIntents", pdf, StringComparison.Ordinal);
    }

    /// <summary>验证 PDF 嵌入字体包含 Unicode 映射，并以透明度图形状态保留半透明图片混合。</summary>
    [Fact]
    public async Task PdfExporterEmbedsUnicodeMappingAndImageTransparency()
    {
        const string redPixelPng = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP4z8DwHwAFgAI/ScL1WQAAAABJRU5ErkJggg==";
        ReportLayoutDocument layout = new()
        {
            Pages =
            [
                new ReportLayoutPage
                {
                    Width = 100,
                    Height = 60,
                    Bands =
                    [
                        new LayoutBand
                        {
                            Bounds = new LayoutRectangle(0, 0, 100, 60),
                            Components =
                            [
                                new LayoutComponent
                                {
                                    Bounds = new LayoutRectangle(10, 10, 35, 25),
                                    Content = new PictureLayoutContent { Source = redPixelPng, SizeMode = PictureSizeMode.Stretch, Transparency = 0.5 },
                                },
                                new LayoutComponent
                                {
                                    Bounds = new LayoutRectangle(8, 43, 84, 10),
                                    Content = new TextLayoutContent { Text = "Invoice 发票 مرحبا 123" },
                                    FontFamily = "Arial",
                                    FontSize = 15,
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        RenderResult result = await new PdfReportExporter().RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Pdf,
            FormatOptions = new PdfExportOptions { EncodingQuality = 101 },
        });

        string pdf = Encoding.Latin1.GetString(result.Content);
        Assert.Contains("/ToUnicode", pdf, StringComparison.Ordinal);
        Assert.Contains("/ExtGState", pdf, StringComparison.Ordinal);
        Assert.Contains("/ca .502", pdf, StringComparison.Ordinal);
    }

    /// <summary>验证 PDF 字体回退分段以 Unicode code point 为单位，不会拆散 emoji 代理对。</summary>
    [Fact]
    public void PdfFontFallbackSegmentsMixedUnicodeText()
    {
        IReadOnlyList<SkiaPdfWriter.FontFamilyRun> runs = SkiaPdfWriter.SegmentFontFamilies("AB中😀CD", "Latin", rune => rune.Value switch
        {
            0x4E2D => "Cjk",
            0x1F600 => "Emoji",
            _ => "Latin",
        });

        Assert.Equal(4, runs.Count);
        Assert.Equal(("AB", "Latin"), (runs[0].Text, runs[0].FontFamily));
        Assert.Equal(("中", "Cjk"), (runs[1].Text, runs[1].FontFamily));
        Assert.Equal(("😀", "Emoji"), (runs[2].Text, runs[2].FontFamily));
        Assert.Equal(("CD", "Latin"), (runs[3].Text, runs[3].FontFamily));
    }

    /// <summary>验证自动换行按文本元素切分，不会把 emoji 代理对拆成无效字符串。</summary>
    [Fact]
    public void PdfWordWrapPreservesUnicodeTextElements()
    {
        IReadOnlyList<string> lines = SkiaPdfWriter.WrapTextElements("A😀BC", 3, value => value.EnumerateRunes().Count());

        Assert.Equal(["A😀B", "C"], lines);
        Assert.All(lines, line => Assert.DoesNotContain('\uFFFD', line));
    }
    /// <summary>验证复杂文字检测覆盖阿拉伯文、希伯来文和印度文字，同时不误判普通中英文。</summary>
    [Fact]
    public void PdfComplexTextShapingDetectsCommonScripts()
    {
        Assert.True(SkiaPdfWriter.UsesComplexTextShaping("مرحبا"));
        Assert.True(SkiaPdfWriter.UsesComplexTextShaping("שלום"));
        Assert.True(SkiaPdfWriter.UsesComplexTextShaping("नमस्ते"));
        Assert.False(SkiaPdfWriter.UsesComplexTextShaping("Invoice 发票"));
    }
    /// <summary>验证不存在的首选字体不会阻止中英混排和 emoji 生成有效 PDF。</summary>
    [Fact]
    public async Task PdfExporterFallsBackForMixedUnicodeGlyphs()
    {
        ReportDocument report = new()
        {
            Pages = [new ReportPage { Bands = [new ReportBand { Height = 25, Components = [new TextObject { Name = "Mixed", Text = "Invoice 发票 😀 مرحبا", Width = 120, Height = 16, FontFamily = "Missing Font Family", FontSize = 14, HorizontalAlignment = TextHorizontalAlignment.Center }] }] }],
        };
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());

        RenderResult result = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });

        Assert.StartsWith("%PDF-1.", Encoding.ASCII.GetString(result.Content, 0, 8), StringComparison.Ordinal);
        Assert.True(result.Content.Length > 1_000);
    }
    private static Task<ReportLayoutDocument> CreateLayoutAsync()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        return new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
    }
    /// <summary>
    /// 验证文本旋转、行高、溢出省略和自动缩小会贯通布局、HTML 与 PDF。
    /// </summary>
    [Fact]
    public async Task AdvancedTextLayoutOptionsFlowThroughRenderers()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        TextObject text = Assert.IsType<TextObject>(report.Pages[0].Bands.SelectMany(band => band.Components).First(component => component is TextObject));
        text.Text = "这是一段用于验证自动缩小和省略号的长文本";
        text.Expression = null;
        text.Width = 18;
        text.Height = 5;
        text.FontSize = 18;
        text.Angle = 30;
        text.Trimming = TextTrimming.EllipsisCharacter;
        text.AutoShrink = TextAutoShrinkMode.FontSize;
        text.AutoShrinkMinSize = 7;
        text.LineHeight = 1.3;

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutComponent component = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).First(item => item.SourceName == text.Name);
        TextLayoutContent content = Assert.IsType<TextLayoutContent>(component.Content);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });

        Assert.Equal(30, content.Angle);
        Assert.Equal(1.3, content.LineHeight);
        Assert.Equal(TextTrimming.EllipsisCharacter, content.Trimming);
        Assert.InRange(component.FontSize ?? 0, 7, 17.99);
        Assert.Contains("rotate(30deg)", html);
        Assert.Contains("line-height:1.3", html);
        Assert.Contains("text-overflow:ellipsis", html);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf.Content, 0, 4));
    }}

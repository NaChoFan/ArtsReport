using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>在实际 PDF 的页面、注释和目标字典中检查链接，防止只保留布局属性却丢失交互行为。</summary>
public sealed class PdfHyperlinkTests
{
    /// <summary>模板表达式给出点击目标，组件显示文字和静态备选地址均不能覆盖本次求值结果。</summary>
    /// <returns>等待布局求值和 PDF 导出完成的任务。</returns>
    [Fact]
    public async Task LayoutExpressionBecomesOneEscapedUriAction()
    {
        var source = new TextObject
        {
            Name = "Order",
            Text = "Order",
            Width = 40,
            Height = 10,
            Hyperlink = new ReportHyperlink
            {
                Kind = ReportHyperlinkKind.Url,
                Value = "https://fallback.example/",
                Expression = "[Order.Url]",
                OpenLinkInNewTab = true,
            },
        };
        var report = new ReportDocument
        {
            Pages = [new ReportPage
            {
                Bands = [new ReportBand { Kind = ReportBandKind.ReportTitle, Height = 15, Components = [source] }],
            }],
        };
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            EvaluateExpression = (expression, _) => expression == "[Order.Url]" ? "https://example.org/(42)?q=单" : null,
        });

        string pdf = await RenderAsync(layout);
        Assert.Single(Regex.Matches(pdf, "/Subtype /Link").Cast<Match>());
        Assert.Contains(@"/URI (https://example.org/\(42\)?q=%E5%8D%95)", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("fallback.example", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("/NewWindow", pdf, StringComparison.Ordinal);
    }

    /// <summary>前向页码和书签链接使用实际物理页序，中文重名书签只绑定第一个可导出的嵌套组件。</summary>
    /// <param name="includeOutlines">是否同时写入独立于超链接目标的大纲目录。</param>
    /// <returns>两页 PDF 导出并检查字典的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InternalLinksResolvePhysicalPageAndFirstNestedBookmark(bool includeOutlines)
    {
        const string bookmark = "章节 (明细)/#1";
        var layout = new ReportLayoutDocument
        {
            Pages =
            [
                Page(new LayoutComponent
                {
                    Bounds = new(12.7, 25.4, 100, 100),
                    Content = new ContainerLayoutContent
                    {
                        Components =
                        [
                            new() { Bounds = new(12.7, 25.4, 25.4, 12.7), HyperlinkKind = ReportHyperlinkKind.PageNumber, HyperlinkValue = "2" },
                            new() { Bounds = new(0, 50.8, 25.4, 12.7), HyperlinkKind = ReportHyperlinkKind.Bookmark, HyperlinkValue = bookmark },
                        ],
                    },
                }),
                Page(new LayoutComponent
                {
                    Bounds = new(12.7, 25.4, 100, 100),
                    Content = new SubreportLayoutContent
                    {
                        ExpandedComponents =
                        [
                            new() { Bounds = new(0, 0, 10, 10), Bookmark = bookmark, Exportable = false },
                            new() { Bounds = new(12.7, 12.7, 10, 10), Bookmark = bookmark },
                            new() { Bounds = new(25.4, 25.4, 10, 10), Bookmark = bookmark },
                        ],
                    },
                }),
            ],
            Outlines = [new LayoutOutlineNode { Text = "独立大纲", PageNumber = 2 }],
        };
        layout.Pages[1].PageNumber = 2;
        string pdf = await RenderAsync(layout, new PdfExportOptions { IncludeOutlines = includeOutlines, SubsetFonts = false });

        Assert.Equal(includeOutlines, pdf.Contains("/Type /Outlines", StringComparison.Ordinal));
        Assert.Equal(2, Regex.Matches(pdf, "/Subtype /Link").Count);
        Assert.Matches(@"/Annots \[\d+ 0 R \d+ 0 R\]", pdf);
        // 页面为 360 × 720 磅，注释矩形的纵坐标从页底计算。两个目标必须指向同一个实际页面对象。
        string secondPage = Regex.Match(pdf, @"/Kids \[\d+ 0 R (\d+) 0 R\]").Groups[1].Value;
        Assert.NotEmpty(secondPage);
        MatchCollection annotations = Regex.Matches(pdf, @"/Rect \[([^\]]+)\]\s*/Dest /(\w+)");
        Assert.Equal(2, annotations.Count);
        AssertCoordinates(annotations[0].Groups[1].Value, 72, 540, 144, 576);
        AssertCoordinates(annotations[1].Groups[1].Value, 36, 468, 108, 504);
        string pageName = annotations[0].Groups[2].Value;
        string bookmarkName = annotations[1].Groups[2].Value;
        Assert.NotEqual(pageName, bookmarkName);
        Assert.Contains($"/{pageName} [{secondPage} 0 R /XYZ 0 720 0]", pdf, StringComparison.Ordinal);
        Assert.Contains($"/{bookmarkName} [{secondPage} 0 R /XYZ 72 612 0]", pdf, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(pdf, "/" + bookmarkName + @"\b").Count);
    }

    /// <summary>不安全或未解析的目标不写注释，也不把隐藏、禁止导出、页面外或零尺寸组件变成点击热点。</summary>
    /// <returns>导出仅有无效目标的 PDF 并确认未添加链接结构的任务。</returns>
    [Fact]
    public async Task UnsafeMissingAndUnrenderedTargetsDoNotCreateAnnotations()
    {
        LayoutRectangle rect = new(5, 5, 30, 10);
        var components = new List<LayoutComponent>
        {
            new() { Bounds = rect, HyperlinkKind = ReportHyperlinkKind.Bookmark, HyperlinkValue = "隐藏" },
            new() { Bounds = rect, HyperlinkKind = ReportHyperlinkKind.DetailReport, HyperlinkValue = "https://example.org/" },
            new() { Bounds = rect, HyperlinkKind = ReportHyperlinkKind.DetailPage, HyperlinkValue = "1" },
            new() { Bounds = rect, Bookmark = "隐藏", IsVisible = false, HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/" },
            new() { Bounds = new(10, 10, 0, 8), HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/" },
            new() { Bounds = new(200, 10, 10, 8), HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/" },
            new() { Bounds = rect, Content = new ContainerLayoutContent
            {
                Components = [new() { Bounds = rect, Exportable = false, Bookmark = "隐藏", HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/" }],
            } },
        };
        foreach (string value in new[] { "javascript:alert(1)", "file:///a", "data:text/plain,b", "/relative", " ", "https://example.org/\r\n" })
            components.Add(new() { Bounds = rect, HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = value });
        foreach (string value in new[] { "-1", "0", "2", "NaN" })
            components.Add(new() { Bounds = rect, HyperlinkKind = ReportHyperlinkKind.PageNumber, HyperlinkValue = value });

        string pdf = await RenderAsync(new ReportLayoutDocument { Pages = [Page([.. components])] });
        Assert.DoesNotContain("/Annots", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("/Dests", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("/Subtype /Link", pdf, StringComparison.Ordinal);
    }

    /// <summary>确认外部链接经页面裁剪后仍能与加密及书签目录共存，密码保护时不泄露明文地址。</summary>
    /// <param name="address">普通邮件地址或路径含有 PDF 流关键字的合法网址。</param>
    /// <returns>同一份布局导出两次并分别检查明文与加密版本的任务。</returns>
    [Theory]
    [InlineData("mailto:billing@example.org")]
    [InlineData("https://example.org/stream/info/endstream?x=4")]
    public async Task ClippedUriSurvivesOutlinesAndEncryption(string address)
    {
        var layout = new ReportLayoutDocument
        {
            Pages = [Page(new LayoutComponent
            {
                Bounds = new(-12.7, 228.6, 25.4, 50.8),
                HyperlinkKind = ReportHyperlinkKind.Url,
                HyperlinkValue = address,
            })],
            Outlines = [new LayoutOutlineNode { Text = "账单" }],
        };
        string plain = await RenderAsync(layout);
        AssertCoordinates(Regex.Match(plain, @"/Rect \[([^\]]+)\]").Groups[1].Value, 0, 0, 36, 72);
        Assert.Contains($"/URI ({address})", plain, StringComparison.Ordinal);

        string encrypted = await RenderAsync(layout, new PdfExportOptions { UserPassword = "sample" });
        Assert.Contains("/Type /Outlines", encrypted, StringComparison.Ordinal);
        Assert.Contains("/Subtype /Link", encrypted, StringComparison.Ordinal);
        Assert.Contains("/Encrypt ", encrypted, StringComparison.Ordinal);
        // 以十六进制存储时每个原始 ASCII 字节都应占两位，防止把网址路径误识为流并截断。
        Assert.Matches(@"/URI <[A-F0-9]{" + (address.Length * 2).ToString(CultureInfo.InvariantCulture) + "}>", encrypted);
        Assert.DoesNotContain(address, encrypted, StringComparison.Ordinal);
    }

    /// <summary>允许 Skia 单精度坐标在千分之一磅内舍入，仍逐点检查裁剪、嵌套偏移和纵轴变换。</summary>
    /// <param name="actual">从 PDF 矩形字典提取的坐标序列。</param>
    /// <param name="expected">由页面物理尺寸独立换算的预期坐标，单位为磅。</param>
    private static void AssertCoordinates(string actual, params double[] expected)
    {
        string[] values = actual.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected.Length, values.Length);
        for (int index = 0; index < values.Length; index++)
            Assert.InRange(double.Parse(values[index], CultureInfo.InvariantCulture), expected[index] - 0.001, expected[index] + 0.001);
    }

    /// <summary>构造十英寸高的测试页面，逻辑页码故意固定为一以检验跨页跳转。</summary>
    /// <param name="components">以毫米定位的顶层布局组件，按实际绘制顺序加入同一报表带。</param>
    /// <returns>尚未写入 PDF 的单页布局。</returns>
    private static ReportLayoutPage Page(params LayoutComponent[] components) => new()
    {
        PageNumber = 1,
        LogicalPageNumber = 1,
        Width = 127,
        Height = 254,
        Bands = [new LayoutBand { Components = [.. components] }],
    };

    /// <summary>通过正式 PDF 导出器取得字节与字符一一对应的文本视图，仅检查未压缩的对象字典。</summary>
    /// <param name="layout">包含已求值组件及目标页的布局。</param>
    /// <param name="options">可选的当次导出设置，缺省使用导出器默认行为。</param>
    /// <returns>实际 PDF 字节的 Latin-1 视图。</returns>
    private static async Task<string> RenderAsync(ReportLayoutDocument layout, PdfExportOptions? options = null)
    {
        var result = await new PdfReportExporter().RenderAsync(new RenderContext
        {
            Format = RenderFormat.Pdf,
            LayoutDocument = layout,
            FormatOptions = options,
        });
        return Encoding.Latin1.GetString(result.Content);
    }
}

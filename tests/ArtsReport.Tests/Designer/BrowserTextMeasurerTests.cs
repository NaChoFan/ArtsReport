using ArtsReport.Tests.Export.Excel;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Services;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using System.Text.RegularExpressions;
using System.Text;
using ArtsReport.Rendering;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using Metrics = ArtsReport.Designer.WebAssembly.Services.BrowserReportTextMeasurer.BrowserTextMetrics;

namespace ArtsReport.Tests.Designer;

/// <summary>浏览器同步测量适配器及真实设计器入口门禁；实际Canvas字体结果另由浏览器验收。</summary>
public sealed class BrowserTextMeasurerTests
{
    /// <summary>浏览器预览保留字符底色，XLSX无法表达时显示中文错误并恢复忙碌状态，不丢编辑。</summary>
    [Fact]
    public async Task BrowserHighlightPreviewAndUnsupportedExportKeepEdits()
    {
        Bridge bridge = VariableBridge(); DesignerState state = new(new BrowserReportTextMeasurer(bridge)); state.AddRichText();
        var source = Assert.IsType<RichTextObject>(state.SelectedComponent); source.IsRtf = true;
        source.Content = @"{\rtf1{\colortbl;\red255\green255\blue0;}\highlight1 H}"; string original = source.Content;
        var html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage); Assert.Contains("background-color:#FFFF00", html);
        Assert.Empty(await state.ExportXlsxDataUrlAsync()); Assert.Contains("字符底色", state.ErrorMessage); Assert.False(state.IsBusy);
        Assert.True(state.HasUnsavedChanges); Assert.Equal(original, source.Content);
    }

    /// <summary>浏览器真实状态入口的RTF测量/预览保留正确颜色索引，不输出ANSI分支红色。</summary>
    [Fact]
    public async Task BrowserPreviewUsesOnlySelectedColorTable()
    {
        Bridge bridge = VariableBridge(); DesignerState state = new(new BrowserReportTextMeasurer(bridge)); state.AddRichText();
        var source = Assert.IsType<RichTextObject>(state.SelectedComponent); source.IsRtf = true;
        source.Content = @"{\rtf1{\upr{{\colortbl;\red255\green0\blue0;}}{\*\ud{\colortbl;;\blue255;\green128;}}}\cf2 A\par\cf3 B}";
        string original = source.Content;
        string html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage);
        Assert.Contains("color:#0000FF", html); Assert.Contains("color:#008000", html); Assert.DoesNotContain("color:#FF0000", html);
        Assert.Equal(original, source.Content);
    }

    /// <summary>浏览器准备与测量只接收Unicode分支的字体及正文，ANSI字体/文字不能被预载或重复测量。</summary>
    [Fact]
    public async Task UnicodeAlternativesReachBrowserWithoutAnsiDuplicates()
    {
        Bridge bridge = VariableBridge(); DesignerState state = new(new BrowserReportTextMeasurer(bridge)); state.AddRichText();
        var source = Assert.IsType<RichTextObject>(state.SelectedComponent); source.IsRtf = true;
        source.Content = @"{\rtf1{\fonttbl{\f0 {\upr{FallbackFont}{\*\ud Arial}};}}\f0{\upr{WrongAnsi}{\*\ud \u20013?\u25991?}}}";
        string html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage); Assert.Contains("中文", html);
        Assert.Contains("Arial", bridge.PreparedFamilies!); Assert.DoesNotContain("FallbackFont", bridge.PreparedFamilies!);
        Assert.Contains("中文", bridge.Texts); Assert.DoesNotContain(bridge.Texts, text => text.Contains("Wrong", StringComparison.Ordinal));
    }

    /// <summary>平铺字体表中的GBK名称在浏览器预加载前已解码，不把RTF转义片段当作字体族。</summary>
    [Fact]
    public async Task PreparationUsesDecodedFontTableNames()
    {
        Bridge bridge = new(); DesignerState state = new(new BrowserReportTextMeasurer(bridge)); state.AddRichText();
        var rich = Assert.IsType<RichTextObject>(state.SelectedComponent);
        rich.IsRtf = true; rich.Content = @"{\rtf1\ansicpg936{\fonttbl\f0\fcharset134 \'cb\'ce\'cc\'e5;}\f0 X}";
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
        Assert.Contains("宋体", bridge.PreparedFamilies!); Assert.DoesNotContain(bridge.PreparedFamilies!, family => family.Contains("\\'", StringComparison.Ordinal));
        Assert.Equal("宋体", JsonSerializer.SerializeToElement(bridge.Style, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }).GetProperty("fontFamily").GetString());
    }

    /// <summary>所有静态候选来源进入同一准备请求，去重且不执行条件/正文表达式或修改模板。</summary>
    [Fact]
    public async Task PreparationCollectsTemplateAndRichTextFontFamilies()
    {
        TableCell cell = new() { FontFamily = "Cell", Expression = "throw if evaluated", ConditionalFormats = [new() { FontFamily = "Cell condition", Condition = "invalid condition" }] };
        RichTextObject rich = new() { IsRtf = true, Content = @"{\rtf1{\fonttbl{\f0 RtfFont;}}\f0 text}", Expression = "not evaluated" };
        ReportDocument report = new() { Styles = [new() { FontFamily = "Named" }, new() { FontFamily = "NoApply", ApplyFont = false }],
            Pages = [new() { Bands = [new() { Components = [
                new ContainerObject { Components = [rich, new TextObject { FontFamily = " Inline ", ConditionalFormats = [new() { FontFamily = "Conditional" }] }] },
                new TableObject { Rows = [new() { Cells = [cell] }] },
                new MatrixObject { Appearance = new() { Headers = [new() { Detail = new() { FontFamily = "Header" } }],
                    Detail = new() { RowHeaders = [new() { FontFamily = "RowHeader" }], Detail = new() { FontFamily = "Detail" },
                        Subtotals = [new() { FontFamily = "ColumnSubtotal" }], Total = new() { FontFamily = "ColumnTotal" } },
                    Subtotals = [new() { Detail = new() { FontFamily = "RowSubtotal" } }], Total = new() { Detail = new() { FontFamily = "RowTotal" } } } },
                new SubreportObject { InlineReport = new() { Styles = [new() { FontFamily = "Subreport" }] } },
                new TextObject { FontFamily = " INLINE " }
            ] }] }] };
        Bridge bridge = new(); await new BrowserReportTextMeasurer(bridge).PrepareAsync(report);
        Assert.Equal(new[] { "Cell", "Cell condition", "ColumnSubtotal", "ColumnTotal", "Conditional", "Detail", "Header", " Inline ", "Microsoft YaHei", "Named",
            "RowHeader", "RowSubtotal", "RowTotal", "RtfFont", "sans-serif", "Subreport" }.Order(StringComparer.OrdinalIgnoreCase), bridge.PreparedFamilies);
        Assert.Empty(bridge.Texts); Assert.Equal(" Inline ", ((ContainerObject)report.Pages[0].Bands[0].Components[0]).Components[1].FontFamily);
        Assert.Equal("throw if evaluated", cell.Expression); Assert.Contains("fonttbl", rich.Content);
    }

    /// <summary>容器/内联子报表循环不使字体扫描挂起；引用共享只访问一次，取消在扫描前生效。</summary>
    [Fact]
    public async Task TemplateFontScanHandlesReferenceCyclesAndCancellation()
    {
        ContainerObject container = new() { FontFamily = "Cycle" }; container.Components.Add(container);
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Components = [container] }] }] };
        report.Pages[0].Bands[0].Components.Add(new SubreportObject { InlineReport = report });
        Bridge bridge = new(); var provider = new BrowserReportTextMeasurer(bridge); await provider.PrepareAsync(report);
        Assert.Contains("Cycle", bridge.PreparedFamilies!); Assert.Equal(3, bridge.PreparedFamilies!.Length);
        using CancellationTokenSource cancelled = new(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PrepareAsync(report, cancelled.Token));
        Assert.Equal(1, bridge.PreparationCount);
    }

    /// <summary>只实现旧准备入口的宿主经新报表重载仍可工作，不强制修改现有测量器。</summary>
    [Fact]
    public async Task ReportAwarePreparationPreservesLegacyProviderContract()
    {
        LegacyPreparation legacy = new(); IReportTextMeasurerPreparation provider = legacy;
        await provider.PrepareAsync(new ReportDocument()); Assert.Equal(1, legacy.Calls);
        await Assert.ThrowsAsync<ArgumentNullException>(() => provider.PrepareAsync(null!));
    }

    private sealed class LegacyPreparation : IReportTextMeasurerPreparation
    {
        internal int Calls { get; private set; }
        public Task PrepareAsync(CancellationToken cancellationToken = default) { Calls++; return Task.CompletedTask; }
    }

    /// <summary>共享入口在等待结束前不测量；结束后预览和导出各准备一次，不改源组件。</summary>
    [Fact]
    public async Task DesignerAwaitsFontPreparationBeforeMeasurement()
    {
        TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Bridge bridge = new() { Preparation = () => ready.Task };
        DesignerState state = new(new BrowserReportTextMeasurer(bridge)); state.AddText();
        var source = Assert.IsType<TextObject>(state.SelectedComponent); source.Text = "waiting"; source.AutoWidth = true; source.FontFamily = "LazyReportFont";
        Task<string> preview = state.PreviewHtmlAsync();
        Assert.False(preview.IsCompleted); Assert.True(state.IsBusy); Assert.Empty(bridge.Texts);
        Assert.Equal(1, bridge.PreparationCount); Assert.Contains("LazyReportFont", bridge.PreparedFamilies!); ready.SetResult();
        Assert.Contains("waiting", await preview); Assert.False(state.IsBusy);
        Assert.NotEmpty(await state.ExportXlsxDataUrlAsync()); Assert.Equal(2, bridge.PreparationCount);
        Assert.Equal("waiting", source.Text);
    }

    /// <summary>字体下载失败沿布局错误通道恢复状态，后续成功重试不丢失编辑。</summary>
    [Fact]
    public async Task FontPreparationFailureIsRecoverable()
    {
        JSException failure = new("字体加载超时"); bool fail = true;
        Bridge bridge = new() { Preparation = () => fail ? Task.FromException(failure) : Task.CompletedTask };
        DesignerState state = new(new BrowserReportTextMeasurer(bridge)); state.AddText();
        Assert.Empty(await state.PreviewHtmlAsync()); Assert.Contains("字体加载超时", state.ErrorMessage);
        Assert.False(state.IsBusy); Assert.True(state.HasUnsavedChanges); Assert.Empty(bridge.Texts);
        fail = false; Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }

    /// <summary>准备可取消且保留JS根因；已取消请求不进入互操作。</summary>
    [Fact]
    public async Task PreparationCancellationAndOriginalFailureArePreserved()
    {
        JSException original = new("font network error");
        Bridge bridge = new() { Preparation = () => Task.FromException(original) };
        var provider = new BrowserReportTextMeasurer(bridge);
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => provider.PrepareAsync());
        Assert.Same(original, error.InnerException);
        using CancellationTokenSource cancelled = new(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PrepareAsync(cancelled.Token));
        Assert.Equal(1, bridge.PreparationCount);
    }
    /// <summary>毫米只换算一次，完整Unicode原文和最终字体样式交给同步浏览器运行时。</summary>
    [Fact]
    public void AdapterForwardsResolvedStyleAndUsesMillimeterMetrics()
    {
        Bridge bridge = new(); var provider = new BrowserReportTextMeasurer(bridge);
        LayoutComponent style = new() { FontFamily = "Arial", FontSize = 18, Bold = true, Italic = true };
        Assert.Equal(25.4, provider.MeasureWidth("AV中😀", style));
        var metrics = provider.MeasureFontMetrics("中", style); Assert.Equal(3, metrics.Ascent); Assert.Equal(1, metrics.Descent);
        provider.MeasureFontMetrics(style); Assert.Equal(new[] { "AV中😀", "中", "" }, bridge.Texts);
        var options = JsonSerializer.SerializeToElement(bridge.Style, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.Equal("Arial", options.GetProperty("fontFamily").GetString()); Assert.Equal(18, options.GetProperty("fontSize").GetDouble());
        Assert.True(options.GetProperty("bold").GetBoolean()); Assert.True(options.GetProperty("italic").GetBoolean());
    }

    /// <summary>坏的浏览器响应不能进入布局几何；无穷、负数、空响应、零行高及总和溢出均拒绝。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void InvalidBridgeMetricsAreRejected(int invalid)
    {
        Bridge bridge = new();
        switch (invalid)
        {
            case 0: bridge.Response!.Width = double.NaN; break;
            case 1: bridge.Response!.Ascent = -1; break;
            case 2: bridge.Response!.Leading = double.PositiveInfinity; break;
            case 3: bridge.Response = new(); break;
            case 4: bridge.Response = null; break;
            case 5: bridge.Response!.Ascent = double.MaxValue; bridge.Response.Descent = double.MaxValue; break;
        }
        Assert.Throws<ReportLayoutException>(() => new BrowserReportTextMeasurer(bridge).MeasureWidth("x", new()));
    }

    /// <summary>桥接异常进入现有中文布局错误通道，并保留原始JS错误，不回退为估算。</summary>
    [Fact]
    public void JavaScriptFailurePreservesOriginalException()
    {
        JSException original = new("字体尚未加载"); Bridge bridge = new() { Failure = original };
        var error = Assert.Throws<ReportLayoutException>(() => new BrowserReportTextMeasurer(bridge).MeasureWidth("x", new()));
        Assert.Same(original, error.InnerException); Assert.Contains("字体尚未加载", error.Message);
    }

    /// <summary>非有限字号在JSON互操作之前拒绝，避免序列化异常绕过设计器布局错误通道。</summary>
    [Fact]
    public void NonFiniteFontSizeFailsBeforeInterop()
    {
        Bridge bridge = new(); var provider = new BrowserReportTextMeasurer(bridge);
        Assert.Throws<ReportLayoutException>(() => provider.MeasureWidth("x", new() { FontSize = double.NaN }));
        Assert.Throws<ReportLayoutException>(() => provider.MeasureWidth("x", new() { FontSize = double.PositiveInfinity }));
        Assert.Empty(bridge.Texts);
    }

    /// <summary>与生产注册相同的构造器注入真正进入预览及XLSX共用布局入口，不只直接测试适配器。</summary>
    [Fact]
    public async Task DesignerDependencyInjectionReachesPreviewAndExport()
    {
        Bridge bridge = new(); ServiceCollection services = new();
        services.AddSingleton<IReportTextMeasurer>(new BrowserReportTextMeasurer(bridge)); services.AddSingleton<DesignerState>();
        using var scope = services.BuildServiceProvider(); var state = scope.GetRequiredService<DesignerState>(); state.AddText();
        var source = Assert.IsType<TextObject>(state.SelectedComponent); source.Text = "browser measured"; source.AutoWidth = true;
        source.Width = 12; source.FontFamily = "Arial"; source.FontSize = 18;
        bool dirty = state.HasUnsavedChanges;
        string html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage); Assert.Contains("browser measured", html);
        Assert.Contains("browser measured", bridge.Texts); int previewCalls = bridge.Texts.Count;
        string url = await state.ExportXlsxDataUrlAsync(); Assert.Null(state.ErrorMessage); Assert.True(bridge.Texts.Count > previewCalls);
        XlsxSchemaValidationTests.AssertValid(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]));
        Assert.Equal(12, source.Width); Assert.Equal(dirty, state.HasUnsavedChanges);
    }

    /// <summary>字体加载/测量失败在设计器状态内显示并退出忙碌状态，不产生成功预览。</summary>
    [Fact]
    public async Task DesignerShowsMeasurementFailureWithoutDiscardingEdits()
    {
        DesignerState state = new(new BrowserReportTextMeasurer(new Bridge { Failure = new JSException("字体正在加载") }));
        state.AddText(); var source = Assert.IsType<TextObject>(state.SelectedComponent); source.AutoWidth = true;
        string result = await state.PreviewHtmlAsync(); Assert.Equal(string.Empty, result);
        Assert.Contains("字体正在加载", state.ErrorMessage); Assert.False(state.IsBusy); Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>浏览器实际适配器使用共享分行器，重复H在两种字号位置仍保留颜色、粗体、下划线和空段落。</summary>
    [Fact]
    public void BrowserRtfMeasurementPreservesMixedStylesAndParagraphs()
    {
        const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}\f0\fs24 {\cf1 HH}{\cf2\fs48\b\ul HH}\par\par Z}";
        var provider = new BrowserReportTextMeasurer(VariableBridge());
        var rows = provider.MeasureRichText(new() { IsRtf = true, Content = rtf }, new() { Bounds = new(0, 0, 4, 1), FontSize = 18 });
        Assert.Equal(new[] { "HHH", "H", "", "Z" }, rows.Select(row => string.Concat(row.Runs.Select(run => run.Text))));
        Assert.Equal(new[] { 6d, 6d, 3d, 3d }, rows.Select(row => row.Height));
        Assert.Equal(new[] { 0, 0, 1, 2 }, rows.Select(row => row.ParagraphIndex));
        var continuation = Assert.Single(rows[1].Runs); Assert.Equal(24, continuation.FontSize);
        Assert.True(continuation.Bold); Assert.True(continuation.Underline); Assert.Equal("#0000FF", continuation.Foreground, ignoreCase: true);
        rows[0].Runs.Last().Text = "changed"; Assert.Equal("H", continuation.Text);
    }

    /// <summary>WASM状态构造器接入RTF增高，HTML使用布局固定毫米行框；不把浏览器默认normal行距当成布局结果。</summary>
    [Fact]
    public async Task DesignerRtfPreviewUsesBrowserMeasuredRows()
    {
        const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0\fs24 HHHH}";
        DesignerState state = new(new BrowserReportTextMeasurer(VariableBridge())); state.AddRichText();
        var source = Assert.IsType<RichTextObject>(state.SelectedComponent);
        source.Content = rtf; source.IsRtf = true; source.IsHtml = false; source.Width = 2; source.Height = 1; source.CanGrow = true;
        var html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage);
        Assert.Equal(2, Regex.Matches(html, "class=\"rtf-measured-line\"").Count);
        Assert.Contains("height:3mm;line-height:3mm", html); Assert.Equal(1, source.Height); Assert.Equal(rtf, source.Content);
        string excel = await state.ExportXlsxDataUrlAsync(); Assert.Null(state.ErrorMessage);
        XlsxSchemaValidationTests.AssertValid(Convert.FromBase64String(excel[(excel.IndexOf(',') + 1)..]));
    }

    /// <summary>测量后的RTF复用独立快照，不调用JS或重新解析完整原文。</summary>
    [Fact]
    public void BrowserPreparedRtfSnapshotDoesNotCallInterop()
    {
        Bridge bridge = new() { Failure = new JSException("不应调用") };
        RichTextLayoutContent content = new() { IsRtf = true, Content = @"{\rtf1 original}",
            MeasuredLines = [new() { Height = 9, ParagraphIndex = 2, Runs = [new() { Text = "selected", Bold = true }] }] };
        var rows = new BrowserReportTextMeasurer(bridge).MeasureRichText(content, new());
        Assert.Empty(bridge.Texts); Assert.Equal(9, Assert.Single(rows).Height);
        rows[0].Runs[0].Text = "changed"; Assert.Equal("selected", content.MeasuredLines[0].Runs[0].Text);
    }

    /// <summary>浏览器RTF适配器在两页布局中只做一次完整测量，分页不得重复字体调用或丢失文字。</summary>
    [Fact]
    public async Task BrowserRtfPaginationUsesPreparedRows()
    {
        RichTextObject rich = new() { IsRtf = true, IsHtml = false, Content = @"{\rtf1\fs24 HHHH}", Width = 1, Height = 1, CanGrow = true, CanBreak = true };
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = 100, Height = 100, LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0 },
            Bands = [new() { Kind = ReportBandKind.ReportTitle, CanBreak = true, Height = 1, Components = [rich] }] }] };
        Bridge baseline = VariableBridge(); await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new BrowserReportTextMeasurer(baseline) });
        report.Pages[0].Settings.Height = 6.01;
        Bridge paged = VariableBridge(); var result = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new BrowserReportTextMeasurer(paged) });
        Assert.Equal(2, result.Pages.Count); Assert.Equal(baseline.Texts.Count, paged.Texts.Count);
        var parts = result.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<RichTextLayoutContent>(component.Content)).ToArray();
        Assert.All(parts, part => { Assert.True(part.IsRtf); Assert.Equal(2, part.MeasuredLines!.Count); });
        Assert.Equal("HHHH", string.Concat(parts.Select(part => RichTextPlainTextConverter.ToPlainText(part).Replace("\n", ""))));
    }

    /// <summary>测量与HTML对RTF TAB使用相同四空格降级；布局Run仍保留原字符，不改源文档。</summary>
    [Fact]
    public async Task MeasuredHtmlTabMatchesBrowserWidthPolicy()
    {
        Bridge bridge = VariableBridge(); var provider = new BrowserReportTextMeasurer(bridge);
        RichTextLayoutContent content = new() { IsRtf = true, Content = @"{\rtf1\fs24 A\tab B}" };
        LayoutComponent component = new() { Bounds = new(0, 0, 100, 3), FontSize = 12, Content = content };
        content.MeasuredLines = provider.MeasureRichText(content, component).ToList();
        Assert.Contains("A    B", bridge.Texts);
        Assert.Equal("A\tB", string.Concat(Assert.Single(content.MeasuredLines).Runs.Select(run => run.Text)));
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Bands = [new() { Components = [component] }] }] } });
        Assert.Contains("A    B", Encoding.UTF8.GetString(output.Content)); Assert.Equal(@"{\rtf1\fs24 A\tab B}", content.Content);
    }

    /// <summary>普通布局按单词边界给自动增高段落折行，并为末行和底部留白同时预留空间。</summary>
    /// <param name="alignment">原件的水平对齐方式。</param>
    /// <param name="justifiedLines">需要两端对齐的非末行数量。</param>
    /// <returns>验证布局的三条物理行与预览 HTML 一致的任务。</returns>
    [Theory]
    [InlineData("Justify", 2)]
    [InlineData("Left", 0)]
    public async Task AutoHeightReservesMeasuredWordsAndBottomPadding(string alignment, int justifiedLines)
    {
        string sample = $"""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Header" Height="5">
              <TextObject Name="Notes" Text="ab cde fgh" Width="30" Height="5" HorzAlign="{alignment}"
                Padding="1, 0, 1, 4" CanGrow="true" CanShrink="true" Font="Arial, 12pt"/>
            </ReportTitleBand></ReportPage></Report>
            """;
        await using MemoryStream input = new(Encoding.UTF8.GetBytes(sample));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
        // 此处不启用 FRX 宿主兼容开关，验证从空白设计、保存为原生模板时也能得到相同的分页依据。
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            PremeasureParagraphs = true,
            TextMeasurer = new BrowserReportTextMeasurer(VariableBridge())
        });
        var band = Assert.Single(Assert.Single(layout.Pages).Bands);
        var component = Assert.Single(band.Components);
        var text = Assert.IsType<TextLayoutContent>(component.Content);
        Assert.Equal(new[] { "ab ", "cde ", "fgh" }, text.MeasuredLines);
        Assert.Equal(3, text.FixedLineHeight, 5);
        Assert.True(component.Bounds.Height >= text.FixedLineHeight * 3 + text.Padding!.Bottom);
        Assert.Equal(component.Bounds.Height, band.Bounds.Height, 5);
        var preview = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(justifiedLines, Regex.Matches(Encoding.UTF8.GetString(preview.Content), "text-align-last:justify").Count);
    }

    /// <summary>验证 RichObject 的段落、半英寸制表位和表达式格式共同决定视觉行。预览与打印共享行框，重新保存保留原生格式位置。</summary>
    [Fact]
    public async Task RichParagraphsKeepWordsAlignmentAndPositionalFormats()
    {
        const string sample = """
            <Report>
              <ReportPage Name="Sheet">
                <ReportTitleBand Name="Head" Width="718" Height="20" CanGrow="true">
                  <RichObject Name="Letter" Width="73" Height="10" CanGrow="true"
                      Text="{\rtf1\ansi\fs24\pard\qc\b [Name]\b0\par\pard\qj\tab black cat\par\pard [Today]\par\par}">
                    <Formats><GeneralFormat/><DateFormat Format="yyyy-MM-dd"/></Formats>
                  </RichObject>
                </ReportTitleBand>
              </ReportPage>
            </Report>
            """;
        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream input = new(Encoding.UTF8.GetBytes(sample));
        var report = await serializer.ReadAsync(input, new ReportLoadOptions());
        await using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new ReportLoadOptions());
        var source = Assert.IsType<RichTextObject>(Assert.Single(Assert.Single(Assert.Single(reopened.Pages).Bands).Components));
        Assert.True(source.KeepExpressionFormat);
        Assert.Equal(2, source.Formats.Count);
        Assert.Null(source.Formats[0].ValueFormat);
        Assert.Equal("yyyy-MM-dd", source.Formats[1].ValueFormat?.Format);
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new()
        {
            TextMeasurer = new BrowserReportTextMeasurer(VariableBridge()),
            EvaluateExpression = (expression, _) => expression.Contains("Today", StringComparison.Ordinal)
                ? new DateTime(2026, 1, 2, 15, 30, 0) : "Robin"
        });
        var component = Assert.Single(Assert.Single(Assert.Single(layout.Pages).Bands).Components);
        var content = Assert.IsType<RichTextLayoutContent>(component.Content);
        var lines = Assert.IsType<List<RichTextMeasuredLine>>(content.MeasuredLines);
        Assert.Equal(["Robin", "\tblack ", "cat", "2026-01-02", ""],
            lines.Select(line => string.Concat(line.Runs.Select(run => run.Text))).ToArray());
        Assert.True(lines[0].Runs[0].Bold);
        Assert.Equal(TextHorizontalAlignment.Center, lines[0].Runs[0].ParagraphAlignment);
        Assert.True(component.Bounds.Height > lines.Sum(line => line.Height));
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(output.Content);
        Assert.Contains("text-align:center", html);
        Assert.Contains("tab-size:12.7mm", html);
        Assert.Single(Regex.Matches(html, "text-align-last:justify").Cast<Match>());
    }

    private static Bridge VariableBridge() => new() { MeasureResult = (text, style) =>
    {
        var options = JsonSerializer.SerializeToElement(style, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        double size = options.GetProperty("fontSize").GetDouble();
        return new() { Width = text.Length * size / 12, Ascent = size / 6, Descent = size / 12 };
    } };

    private sealed class Bridge : IJSInProcessRuntime
    {
        internal Func<Task>? Preparation { get; init; }
        internal int PreparationCount { get; private set; }
        internal string[]? PreparedFamilies { get; private set; }
        internal Func<string, object?, Metrics?>? MeasureResult { get; init; }
        internal Metrics? Response { get; set; } = new() { Width = 25.4, Ascent = 3, Descent = 1 };
        internal JSException? Failure { get; init; }
        internal List<string> Texts { get; } = [];
        internal object? Style { get; private set; }
        public TValue Invoke<TValue>(string identifier, params object?[]? args)
        {
            Assert.Equal("artsReportText.measure", identifier); Texts.Add(Assert.IsType<string>(args![0])); Style = args[1];
            if (Failure is not null) throw Failure;
            return (TValue)(object)(MeasureResult is { } measure ? measure(Texts[^1], Style) : Response)!;
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, default, args);
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Assert.Equal("artsReportText.prepare", identifier); cancellationToken.ThrowIfCancellationRequested(); PreparationCount++;
            PreparedFamilies = args is { Length: > 1 } ? args[1] as string[] : null;
            if (Preparation is { } prepare) await prepare().WaitAsync(cancellationToken);
            return default!;
        }
    }
}

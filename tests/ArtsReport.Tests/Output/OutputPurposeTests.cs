using System.IO.Compression;
using System.Text;
using ArtsReport.Application;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Output;

/// <summary>核验同一准备结果在预览、下载和打印之间切换，不让分页副本丢失限制与导航。</summary>
public sealed class OutputPurposeTests
{
    /// <summary>从真实 FRX 载入后经三种模板格式分别重开，检查跨页表格与前后移动的组件。</summary>
    /// <param name="extension">本轮往返的模板后缀。</param>
    /// <returns>模板读取、写出、再次读取和准备完成的任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("artsreport.xml")]
    [InlineData("artsreport.json")]
    public async Task TableFragmentsKeepPoliciesAndLinks(string extension)
    {
        var templates = FastReportTemplateServiceFactory.Create();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "conditional-output.frx"));
        var source = await templates.LoadAsync(input, "sample.frx");
        using var stream = new MemoryStream();
        await templates.SaveAsync(stream, "sample." + extension, source);
        stream.Position = 0;
        var report = await templates.LoadAsync(stream, "sample." + extension);
        var evaluator = new BasicReportExpressionEvaluator();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (code, context) => evaluator.Evaluate(code, new() { ExecutionContext = context }),
        });

        Assert.Equal(2, layout.Pages.Count);
        var all = layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).ToArray();
        Assert.False(all.Single(c => c.SourceName == "Before").Exportable);
        Assert.False(all.Single(c => c.SourceName == "After").Printable);
        var fragments = all.Where(c => c.SourceName == "Items").ToArray();
        Assert.Equal(2, fragments.Length);
        Assert.All(fragments, item =>
        {
            Assert.True(item.IsVisible && item.Printable);
            Assert.False(item.Exportable);
            Assert.Equal("items", item.Bookmark);
            Assert.Equal(ReportHyperlinkKind.Url, item.HyperlinkKind);
            Assert.Equal("https://example.org/order", item.HyperlinkValue);
            Assert.True(item.HyperlinkOpenInNewTab);
        });

        string download = await ReadTextAsync(layout, RenderFormat.Html, RenderPurpose.Export);
        Assert.Contains("download", download);
        Assert.DoesNotContain("screen", download);
        Assert.DoesNotContain("row-one", download);
        Assert.DoesNotContain("row-two", download);
        string print = await ReadTextAsync(layout, RenderFormat.Html, RenderPurpose.Print);
        Assert.Contains("row-one", print);
        Assert.Contains("row-two", print);
        Assert.DoesNotContain("download", print);
        Assert.DoesNotContain("screen", print);
        string preview = await ReadTextAsync(layout, RenderFormat.Html, RenderPurpose.Preview);
        Assert.Contains("screen", preview);
        Assert.Contains("data-printable=\"false\"", preview);
        Assert.Contains("href=\"https://example.org/order\"", preview);
    }

    /// <summary>按行求值应覆盖静态开关，输出时不可重新读取当前行。未知值或缺少求值器时禁止放行。</summary>
    [Fact]
    public void ConditionsAreBooleanAndFrozenAtPreparation()
    {
        var source = new TextObject
        {
            Name = "Note", Text = "internal", Width = 20, Height = 8, Printable = false,
            PrintableExpression = "[Fields.Allow]", ExportableExpression = "![Fields.Allow]",
        };
        var factory = new ReportComponentLayoutFactory();
        var evaluator = new BasicReportExpressionEvaluator();
        var options = new ReportLayoutOptions
        {
            EvaluateExpression = (code, context) => evaluator.Evaluate(code, new() { ExecutionContext = context }),
        };
        options.ExecutionContext.CurrentRow = new ReportDataRow(new Dictionary<string, object?> { ["Allow"] = true });
        var first = factory.Create(source, 0, options);
        options.ExecutionContext.CurrentRow = new ReportDataRow(new Dictionary<string, object?> { ["Allow"] = false });
        var second = factory.Create(source, 0, options);
        Assert.True(first.Printable && !first.Exportable);
        Assert.True(!second.Printable && second.Exportable);
        Assert.Throws<ReportLayoutException>(() => factory.Create(source, 0, new()));
        source.ExportableExpression = "\"true\"";
        Assert.Contains("ExportableExpression", Assert.Throws<ReportLayoutException>(() => factory.Create(source, 0, options)).Message);
    }

    /// <summary>在真实导出内容中验证多级容器、内联子报表、不可见祖先和出纸与下载的独立条件。</summary>
    /// <param name="format">可回读文字的文件类型。</param>
    /// <returns>三次渲染和必要的解包读取完成的任务。</returns>
    [Theory]
    [InlineData(RenderFormat.Html)]
    [InlineData(RenderFormat.Csv)]
    [InlineData(RenderFormat.Xml)]
    [InlineData(RenderFormat.Svg)]
    [InlineData(RenderFormat.Xlsx)]
    [InlineData(RenderFormat.Ods)]
    [InlineData(RenderFormat.Docx)]
    [InlineData(RenderFormat.Odt)]
    [InlineData(RenderFormat.Rtf)]
    [InlineData(RenderFormat.Json)]
    public async Task NestedComponentsHonorIndependentOutputs(RenderFormat format)
    {
        var inner = new SubreportLayoutContent
        {
            ExpandedComponents =
            [
                Text("ONLYPRINT", 0, false, true),
                Text("ONLYFILE", 12, true, false),
                Text("ONLYSCREEN", 24, false, false),
            ],
        };
        var parent = new LayoutComponent
        {
            Bounds = new(1, 2, 56, 44), ComponentKind = "ContainerObject",
            Content = new ContainerLayoutContent
            {
                Components = [new() { Bounds = new(1, 2, 50, 40), ComponentKind = "SubreportObject", Content = inner }],
            },
        };
        ReportLayoutDocument layout = new()
        {
            Pages = [new() { PageNumber = 1, Width = 80, Height = 80, Bands = [new() { Components = [parent] }] }],
        };
        string file = await ReadTextAsync(layout, format, RenderPurpose.Export);
        Assert.Contains("ONLYFILE", file);
        Assert.DoesNotContain("ONLYPRINT", file);
        Assert.DoesNotContain("ONLYSCREEN", file);
        string print = await ReadTextAsync(layout, format, RenderPurpose.Print);
        Assert.Contains("ONLYPRINT", print);
        Assert.DoesNotContain("ONLYFILE", print);
        Assert.DoesNotContain("ONLYSCREEN", print);
        Assert.Contains("ONLYSCREEN", await ReadTextAsync(layout, format, RenderPurpose.Preview));
        Assert.Equal(3, inner.ExpandedComponents.Count);
        parent.Exportable = false;
        Assert.Empty(layout.ForOutput(RenderPurpose.Export).Pages[0].Bands[0].Components);
        parent.IsVisible = false;
        Assert.Empty(layout.ForOutput(RenderPurpose.Preview).Pages[0].Bands[0].Components);
    }

    /// <summary>成功展开但全部后代被过滤时不显示缺模板诊断，父级书签和后续预览仍有效。</summary>
    /// <returns>同一布局导出和预览的核对任务。</returns>
    [Fact]
    public async Task SuppressedChildrenDoNotRevealSubreportSource()
    {
        var component = new LayoutComponent
        {
            ComponentKind = "SubreportObject", Bounds = new(0, 0, 50, 20), Bookmark = "outer",
            Content = new SubreportLayoutContent
            {
                TemplateReference = "private-layout.frx", DataSourceName = "private-data",
                ExpandedComponents = [Text("ONLYSCREEN", 0, false, false)],
            },
        };
        var layout = new ReportLayoutDocument
        {
            Pages = [new() { PageNumber = 1, Width = 80, Height = 80, Bands = [new() { Components = [component] }] }],
        };
        var html = await ReadTextAsync(layout, RenderFormat.Html, RenderPurpose.Export);
        Assert.Contains("bookmark-outer", html);
        Assert.DoesNotContain("private-", html);
        Assert.DoesNotContain("ONLYSCREEN", html);
        Assert.Contains("ONLYSCREEN", await ReadTextAsync(layout, RenderFormat.Html, RenderPurpose.Preview));
    }

    /// <summary>构造分离的文本区域，避免表格格式将样本识别为重叠对象。</summary>
    /// <param name="text">用于回读的唯一原始值。</param>
    /// <param name="top">距父组件顶部的毫米数。</param>
    /// <param name="exportable">是否导出。</param>
    /// <param name="printable">是否打印。</param>
    /// <returns>尺寸固定的文本组件。</returns>
    private static LayoutComponent Text(string text, double top, bool exportable, bool printable) => new()
    {
        ComponentKind = "TextObject", SourceName = "cell", Bounds = new(0, top, 35, 8),
        Content = new TextLayoutContent { Text = text }, Exportable = exportable, Printable = printable,
    };

    /// <summary>从产品注册的导出器回读正文，办公文档逐个读取 XML 部件以检查内容和媒体关系。</summary>
    /// <param name="layout">同一份已准备快照。</param>
    /// <param name="format">文件类型。</param>
    /// <param name="purpose">本次用途。</param>
    /// <returns>纯文本文件内容或 ZIP 内的 XML 串联结果。</returns>
    private static async Task<string> ReadTextAsync(ReportLayoutDocument layout, RenderFormat format, RenderPurpose purpose)
    {
        var result = await ReportRenderServiceFactory.CreateDefault().RenderAsync(new()
        {
            LayoutDocument = layout, Format = format, Purpose = purpose,
        });
        if (!result.Content.AsSpan().StartsWith("PK"u8)) return Encoding.UTF8.GetString(result.Content);
        using var archive = new ZipArchive(new MemoryStream(result.Content));
        var text = new StringBuilder();
        foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            text.Append(await reader.ReadToEndAsync());
        }
        return text.ToString();
    }
}

using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Compatibility.FastReport;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ArtsReport.Tests.Text;

/// <summary>字符底色须跟随样式片段而非整格填充；不支持格式必须明确诊断，不能悄悄丢弃。</summary>
public sealed class RtfBackgroundTests
{
    private const string Prefix = @"{\rtf1{\fonttbl\f0 Arial;}{\colortbl;\red255\green255\blue0;\red0\green255\blue255;}\f0\fs24 ";

    /// <summary>cb与highlight共用字符底色，组退出恢复、零号自动色及plain复位；相同字体不能把不同底色合并。</summary>
    [Fact]
    public void ParserPreservesCharacterBackgroundAndScopes()
    {
        string rtf = Prefix + @"A{\cb1 B}{\highlight2 C}D\highlight1 E\highlight0 F\cb1 G\plain H}";
        var runs = RichTextPlainTextConverter.ParseRtfRuns(rtf);
        Assert.Equal(new[] { "A", "B", "C", "D", "E", "F", "G", "H" }, runs.Select(run => run.Text));
        Assert.Equal(new[] { null, "#FFFF00", "#00FFFF", null, "#FFFF00", null, "#FFFF00", null }, runs.Select(run => run.Background));
        Assert.Equal("ABCDEFGH", RichTextPlainTextConverter.FromRtf(rtf));
    }

    /// <summary>所有公共复制/视觉折行入口都保留底色，分页样式副本不反向改写源片段。</summary>
    [Fact]
    public void WrappingAndSnapshotsKeepIndependentBackgrounds()
    {
        var lines = RichTextVisualLineBuilder.Build(new() { IsRtf = true, Content = Prefix + @"\highlight1 HHH}" }, 1,
            runs => new() { Width = string.Concat(runs.Select(run => run.Text)).Length, Height = 3 });
        Assert.Equal(3, lines.Count); Assert.All(lines.SelectMany(line => line.Runs), run => Assert.Equal("#FFFF00", run.Background));
        RichTextMeasuredLine line = new() { Height = 3, Runs = lines[0].Runs.ToList() }; var clone = line.Clone();
        clone.Runs[0].Background = "#000000"; Assert.Equal("#FFFF00", line.Runs[0].Background);
        Assert.Equal("#FFFF00", line.Runs[0].WithText("copied").Background);
    }

    /// <summary>实际快照优先于整篇原文；纯换行/空片段不误报可见底色，空格则有真实字符面积。</summary>
    [Theory]
    [InlineData("", false)] [InlineData("\n", false)] [InlineData(" ", true)] [InlineData("X", true)]
    public void BackgroundCapabilityCheckUsesDisplayedCharacters(string text, bool expected)
    {
        RichTextLayoutContent content = new() { IsRtf = true, Content = Prefix + @"\highlight2 Wrong}",
            MeasuredLines = [new() { Height = 3, Runs = [new() { Text = text, Background = "#FFFF00" }] }] };
        Assert.Equal(expected, RichTextPlainTextConverter.HasRtfCharacterBackground(content));
    }

    /// <summary>HTML只允许标准十六进制底色，不把调用方构造的非法背景字符串拼入CSS。</summary>
    [Fact]
    public async Task HtmlKeepsBackgroundAndRejectsInjectedCss()
    {
        var context = Context(Prefix + @"\highlight1 H\highlight0 X}");
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("background-color:#FFFF00", html);
        var rich = (RichTextLayoutContent)context.LayoutDocument.Pages[0].Bands[0].Components[0].Content!;
        RichTextLayoutRun run = new() { Text = "safe" };
        rich.MeasuredLines = [new() { Height = 3, Runs = [run] }];
        string withoutBackground = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("safe", withoutBackground);

        // 非法底色应与未设置底色产生相同输出，即使页面自带样式也使用 inset。
        run.Background = "red;inset:0;position:fixed";
        html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Equal(withoutBackground, html);
    }

    /// <summary>字符底色不冒充整格填充；XLSX仍诊断，SVG输出轮廓，显式纯文本降级继续可导出。</summary>
    [Fact]
    public async Task UnsupportedFormatsFailAndExplicitPlainTextStillWorks()
    {
        var context = Context(Prefix + @"\highlight1 H}");
        var excel = await Assert.ThrowsAsync<ReportRenderingException>(() => new XlsxReportExporter().RenderAsync(context)); Assert.Contains("字符底色", excel.Message);
        var svg = await new SvgReportExporter().RenderAsync(context); Assert.Contains("rtf-vector", Encoding.UTF8.GetString(svg.Content));
        ((RichTextLayoutContent)context.LayoutDocument.Pages[0].Bands[0].Components[0].Content!).ConvertRichText = false;
        var plain = await new XlsxReportExporter().RenderAsync(context); XlsxSchemaValidationTests.AssertValid(plain.Content);
        Assert.NotEmpty((await new SvgReportExporter().RenderAsync(context)).Content);
    }

    /// <summary>真实FRX两种分页保留底色；Word使用可编辑字符shd并通过Schema，原RTF不改写。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FrxPaginationAndDocxKeepRunBackground(bool oldStyle)
    {
        FrxReportTemplateSerializer serializer = new();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-background.frx"));
        var report = await serializer.ReadAsync(input, new()); var source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]);
        source.OldBreakStyle = oldStyle; string original = source.Content;
        var whole = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer() });
        var measured = Assert.IsType<RichTextLayoutContent>(whole.Pages[0].Bands[0].Components[0].Content).MeasuredLines!;
        report.Pages[0].Settings.Height = measured[0].Height + .01;
        var paged = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer() }); Assert.Equal(2, paged.Pages.Count);
        var colors = paged.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .SelectMany(component => Assert.IsType<RichTextLayoutContent>(component.Content).MeasuredLines!).SelectMany(line => line.Runs).Select(run => run.Background);
        Assert.Equal(new[] { "#FFFF00", "#00FFFF" }, colors);
        var svgResult = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = paged });
        var svg = XDocument.Parse(Encoding.UTF8.GetString(svgResult.Content)); XNamespace svgNs = "http://www.w3.org/2000/svg";
        Assert.Equal(2, svg.Descendants(svgNs + "svg").Count(node => (string?)node.Attribute("class") == "rtf-vector"));
        Assert.NotEmpty(svg.Descendants(svgNs + "path")); Assert.Empty(svg.Descendants(svgNs + "image"));
        Assert.Equal(new[] { "yellow", "aqua" }, svg.Descendants(svgNs + "svg").Where(node => (string?)node.Attribute("class") == "rtf-vector")
            .Descendants(svgNs + "rect").Select(node => (string?)node.Attribute("fill")).Where(fill => fill is not null));
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = paged }); DocxExportTests.AssertValid(result.Content);
        using (ZipArchive package = new(new MemoryStream(result.Content)))
        {
            using var body = package.GetEntry("word/document.xml")!.Open(); XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var fills = XDocument.Load(body).Descendants(ns + "rPr").Elements(ns + "shd").Select(node => node.Attribute(ns + "fill")?.Value);
            Assert.Equal(new[] { "FFFF00", "00FFFF" }, fills);
        }
        await using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        Assert.Equal(original, Assert.Single(XDocument.Load(saved).Descendants("RichObject")).Attribute("Text")?.Value); Assert.Equal(original, source.Content);
    }

    private static RenderContext Context(string rtf) => new() { LayoutDocument = new() { Pages = [new() { Width = 100, Height = 100,
        Bands = [new() { Components = [new() { Bounds = new(0, 0, 90, 10), Content = new RichTextLayoutContent { IsRtf = true, Content = rtf } }] }] }] } };
}

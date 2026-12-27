using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Rendering;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ArtsReport.Tests.Text;

/// <summary>颜色索引来自真实colortbl的分号条目，不由全文中出现的RGB三元组推断。</summary>
public sealed class RtfColorTableTests
{
    /// <summary>通道可无序/省略，空条目保留索引，非表目标和未选分支不污染实际颜色。</summary>
    [Theory]
    [InlineData(@"{\rtf1{\colortbl;\green128\red255\blue0;}\cf1 X}", "#FF8000")]
    [InlineData(@"{\rtf1{\colortbl;\red255;}\cf1 X}", "#FF0000")]
    [InlineData(@"{\rtf1{\colortbl;;\blue255;}\cf2 X}", "#0000FF")]
    [InlineData(@"{\rtf1{\colortbl\red0\green0\blue0;}\cf0 X}", "#000000")]
    [InlineData(@"{\rtf1{\colortbl;\red255;}\cf0 X}", null)]
    [InlineData(@"{\rtf1\red255\green0\blue0\cf1 X}", null)]
    [InlineData(@"{\rtf1{\*\comment\red255\green0\blue0;}{\colortbl;\red0\green0\blue255;}\cf1 X}", "#0000FF")]
    [InlineData(@"{\rtf1{\colortbl;{\*\comment\red255\green0\blue0;}\red0\green0\blue255;}\cf1 X}", "#0000FF")]
    [InlineData(@"{\rtf1{\upr{{\colortbl;\red255\green0\blue0;}}{\*\ud{\colortbl;\red0\green0\blue255;}}}\cf1 X}", "#0000FF")]
    [InlineData(@"{\rtf1{\colortbl;{\upr{\red255;}{\*\ud\blue255;}}\green128;}\cf2 X}", "#008000")]
    [InlineData(@"{\rtf1{\colortbl;{\*\unknown{\*\ud\red255\green0\blue0;}}\blue255;}\cf1 X}", "#0000FF")]
    [InlineData(@"{\rtf1{\colortbl;\red-1\green256\blue0;}\cf1 X}", "#00FF00")]
    public void ColorIndexesFollowActualSemicolonEntries(string rtf, string? expected)
    {
        var run = Assert.Single(RichTextPlainTextConverter.ParseRtfRuns(rtf));
        Assert.Equal("X", run.Text); Assert.Equal(expected, run.Foreground);
        Assert.Equal("X", RichTextPlainTextConverter.FromRtf(rtf));
    }

    /// <summary>每个分号重置通道；显式黑色与自动色不同，分组结束恢复正文颜色索引。</summary>
    [Fact]
    public void ChannelsResetAndBodyColorScopeRestores()
    {
        const string rtf = @"{\rtf1{\colortbl;\red255;\green128;\red0;}\cf1 A{\cf2 B}C\cf3 D\plain E}";
        var runs = RichTextPlainTextConverter.ParseRtfRuns(rtf);
        Assert.Equal(new[] { "#FF0000", "#008000", "#FF0000", "#000000", null }, runs.Select(run => run.Foreground));
        Assert.Equal("ABCDE", string.Concat(runs.Select(run => run.Text)));
    }

    /// <summary>规范要求颜色定义必须以分号结束；不能自动补齐并悄悄改变索引。</summary>
    [Theory]
    [InlineData(@"{\rtf1{\colortbl;\red255}\cf1 X}")]
    [InlineData(@"{\rtf1{\colortbl;\blue255")]
    public void UnterminatedColorDefinitionFailsExplicitly(string rtf) =>
        Assert.Contains("分号", Assert.Throws<ReportLayoutException>(() => RichTextPlainTextConverter.FromRtf(rtf)).Message);

    /// <summary>人工FRX的选中颜色表在两种分页、HTML和Office包中保持蓝/绿，不重新求值或改写原文。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ActualColorIndexesReachPaginationAndExports(bool oldStyle)
    {
        FrxReportTemplateSerializer serializer = new();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-colors.frx"));
        var report = await serializer.ReadAsync(input, new()); var source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]);
        source.OldBreakStyle = oldStyle; string original = source.Content;
        var whole = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer() });
        var wholeContent = Assert.IsType<RichTextLayoutContent>(whole.Pages[0].Bands[0].Components[0].Content);
        var measured = wholeContent.MeasuredLines!;
        Assert.Equal(new[] { "#0000FF", "#008000" }, measured.Select(line => Assert.Single(line.Runs).Foreground));
        report.Pages[0].Settings.Height = measured[0].Height + .01;
        int evaluations = 0; source.Expression = "[Rtf]";
        var paged = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer(), EvaluateExpression = (_, _) => { evaluations++; return original; } });
        Assert.Equal(1, evaluations); Assert.Equal(2, paged.Pages.Count);
        var parts = paged.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<RichTextLayoutContent>(component.Content));
        Assert.Equal(new[] { "#0000FF", "#008000" }, parts.SelectMany(content => content.MeasuredLines!).Select(line => Assert.Single(line.Runs).Foreground));
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = paged })).Content);
        Assert.Contains("color:#0000FF", html); Assert.Contains("color:#008000", html); Assert.DoesNotContain("color:#FF0000", html);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = paged }); DocxExportTests.AssertValid(word.Content);
        using (ZipArchive package = new(new MemoryStream(word.Content)))
        {
            using var body = package.GetEntry("word/document.xml")!.Open(); XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var colors = XDocument.Load(body).Descendants(ns + "color").Select(node => node.Attribute(ns + "val")?.Value).ToArray();
            Assert.Contains("0000FF", colors); Assert.Contains("008000", colors); Assert.DoesNotContain("FF0000", colors);
        }
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = paged }); XlsxSchemaValidationTests.AssertValid(excel.Content);
        using (ZipArchive package = new(new MemoryStream(excel.Content)))
        {
            var sheets = package.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
            var colors = sheets.SelectMany(entry => { using var body = entry.Open(); return XDocument.Load(body)
                .Descendants(XName.Get("color", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Select(node => node.Attribute("rgb")?.Value).ToArray(); }).ToArray();
            Assert.Contains("FF0000FF", colors); Assert.Contains("FF008000", colors); Assert.DoesNotContain("FFFF0000", colors);
        }
        await using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        Assert.Equal(original, Assert.Single(XDocument.Load(saved).Descendants("RichObject")).Attribute("Text")?.Value); Assert.Equal(original, source.Content);
    }
}

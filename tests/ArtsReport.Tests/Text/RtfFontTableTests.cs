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

/// <summary>字体表必须按RTF组和控制字解析，不能用仅覆盖简单分组项的正则反查全文。</summary>
public sealed class RtfFontTableTests
{
    /// <summary>平铺/分组字体表共用名称与编码，Unicode/旧代码页名称解码后再交给字体选择。</summary>
    [Theory]
    [InlineData(@"{\rtf1{\fonttbl\f0\fnil Arial;\f1\fnil Courier New;}\f1 X}", "Courier New", "X")]
    [InlineData(@"{\rtf1\ansicpg1252{\fonttbl\f0\fcharset134 Chinese;}\f0 \'d6\'d0}", "Chinese", "中")]
    [InlineData(@"{\rtf1\ansicpg936{\fonttbl{\f0\fcharset134 \'cb\'ce\'cc\'e5;}}\f0 X}", "宋体", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0 \u23435?\u20307?;}}\f0 X}", "宋体", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0\cpg932 \'93\'fa\'96\'7b;}}\f0 X}", "日本", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0 A \{B\}\\C;}}\f0 X}", @"A {B}\C", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0\fnil{\*\panose 020B0604020202020204}Arial;}}\f0 X}", "Arial", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0 Primary{\*\falt Alternative};}}\f0 X}", "Primary", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0{\*\fname NonTagged;}Primary;}}\f0 X}", "Primary", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0 Arial{\*\fontemb\bin3 }{}};}}\f0 X}", "Arial", "X")]
    [InlineData(@"{\rtf1{\fonttbl{\f0 Arial;}}{\*\comment{\fonttbl{\f0 Fake;}}}\f0 X}", "Arial", "X")]
    public void FontNamesAndEncodingUseTheActualFontTable(string rtf, string family, string text)
    {
        var run = Assert.Single(RichTextPlainTextConverter.ParseRtfRuns(rtf));
        Assert.Equal(text, run.Text); Assert.Equal(family, run.FontFamily);
        Assert.Equal(text, RichTextPlainTextConverter.FromRtf(rtf));
    }

    /// <summary>正文中形似字体定义的嵌套文本不是字体表，不能污染已声明字体。</summary>
    [Fact]
    public void BodyGroupsCannotRedefineTheFontTable()
    {
        var runs = RichTextPlainTextConverter.ParseRtfRuns(@"{\rtf1{\fonttbl{\f0 Actual;}}\f0 {\f0 Pretend;}X}");
        Assert.All(runs, run => Assert.Equal("Actual", run.FontFamily));
        Assert.Equal("Pretend;X", string.Concat(runs.Select(run => run.Text)));
    }

    /// <summary>非零默认字体从真实控制字读取，plain恢复同一字体，不从正文或未知目标反查deff。</summary>
    [Fact]
    public void DefaultFontAndPlainRestoreDecodedFamily()
    {
        const string rtf = @"{\rtf1\deff1{\fonttbl\f0 Arial;\f1 \u23435?\u20307?;}A{\f0 B}\f0 C\plain D}";
        var runs = RichTextPlainTextConverter.ParseRtfRuns(rtf);
        Assert.Equal(new[] { "宋体", "Arial", "宋体" }, runs.Select(run => run.FontFamily));
        Assert.Equal(new[] { "A", "BC", "D" }, runs.Select(run => run.Text));
    }

    /// <summary>真实FRX流水线使用解码字体名并原样写回RTF；Office文件不能保存字节转义作为字体族。</summary>
    [Fact]
    public async Task FlatEncodedFontTableReachesLayoutAndOfficeDeclarations()
    {
        FrxReportTemplateSerializer serializer = new();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-font-table.frx"));
        var report = await serializer.ReadAsync(input, new()); var source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]); string original = source.Content;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer() });
        var content = Assert.IsType<RichTextLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal("中文\nLatin", RichTextPlainTextConverter.ToPlainText(content));
        Assert.Equal(new[] { "宋体", "Courier New" }, content.MeasuredLines!.Select(line => Assert.Single(line.Runs).FontFamily));
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("font-family:'宋体'", html); Assert.Contains("font-family:'Courier New'", html);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(word.Content);
        using (ZipArchive package = new(new MemoryStream(word.Content)))
        {
            using var body = package.GetEntry("word/document.xml")!.Open(); XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var fonts = XDocument.Load(body).Descendants(ns + "rFonts").Select(node => node.Attribute(ns + "ascii")?.Value).ToArray();
            Assert.Contains("宋体", fonts); Assert.Contains("Courier New", fonts);
        }
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(excel.Content);
        using (ZipArchive package = new(new MemoryStream(excel.Content)))
        {
            using var sheet = package.GetEntry("xl/worksheets/sheet1.xml")!.Open(); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var fonts = XDocument.Load(sheet).Descendants(ns + "rFont").Select(node => node.Attribute("val")?.Value).ToArray();
            Assert.Contains("宋体", fonts); Assert.Contains("Courier New", fonts);
        }
        await using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        Assert.Equal(original, Assert.Single(XDocument.Load(saved).Descendants("RichObject")).Attribute("Text")?.Value); Assert.Equal(original, source.Content);
    }
}

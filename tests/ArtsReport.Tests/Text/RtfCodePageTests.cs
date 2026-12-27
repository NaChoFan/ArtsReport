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

/// <summary>RTF十六进制文本须按文档/字体代码页解码，不能把每个字节强制转换为Unicode字符。</summary>
public sealed class RtfCodePageTests
{
    /// <summary>代码页跨平台固定，不依赖宿主当前ANSI设置；多字节及Unicode后备区不能乱码或重复输出。</summary>
    [Theory]
    [InlineData(@"{\rtf1\ansi \'80\'93A\'94}", "€“A”")]
    [InlineData(@"{\rtf1\ansi\ansicpg936 \'d6\'d0\'ce\'c4}", "中文")]
    [InlineData(@"{\rtf1\ansicpg950 \'a4\'a4}", "中")]
    [InlineData(@"{\rtf1\ansicpg932 \'93\'fa\'96\'7b}", "日本")]
    [InlineData(@"{\rtf1\ansicpg1251 \'cf\'f0\'e8\'e2\'e5\'f2}", "Привет")]
    [InlineData(@"{\rtf1\ansicpg65001 \'e4\'b8\'ad}", "中")]
    [InlineData(@"{\rtf1\mac \'8e}", "é")]
    [InlineData(@"{\rtf1\pc \'80}", "Ç")]
    [InlineData(@"{\rtf1\pca \'82}", "é")]
    [InlineData(@"{\rtf1\ansicpg1252 \'e9{\ansicpg1251 \'cf}\'e9}", "éПé")]
    [InlineData(@"{\rtf1\ansicpg936\uc2\u20013\'d6\'d0\'ce\'c4}", "中文")]
    [InlineData("{\\rtf1\\ansicpg936 \\'d6\r\n\\'d0}", "中")]
    [InlineData(@"{\rtf1\ansicpg932 \'95\\}", "表")]
    [InlineData(@"{\rtf1\ansicpg936 \'81@}", "丂")]
    [InlineData(@"{\rtf1\ansicpg936 ÖÐ}", "中")]
    public void HexTextUsesDeclaredCodePage(string rtf, string expected)
    {
        Assert.Equal(expected, RichTextPlainTextConverter.FromRtf(rtf));
        Assert.Equal(expected, string.Concat(RichTextPlainTextConverter.ParseRtfRuns(rtf).Select(run => run.Text)));
    }

    /// <summary>字体字符集与显式字体代码页可覆盖文档默认；分组结束恢复字体，plain回到默认字体。</summary>
    [Fact]
    public void FontCharsetAndExplicitCodePageFollowFontSelection()
    {
        const string rtf = @"{\rtf1\ansicpg1252\deff0{\fonttbl{\f0\fcharset134 Chinese;}{\f1\fcharset204 Russian;}{\f2\cpg950 Traditional;}}\f0 \'d6\'d0{\b\f1 \'cf\'f0}\'ce\'c4\f2 \'a4\'a4\plain \'d6\'d0}";
        Assert.Equal("中Пр文中中", RichTextPlainTextConverter.FromRtf(rtf));
        var runs = RichTextPlainTextConverter.ParseRtfRuns(rtf);
        Assert.Contains(runs, run => run.Text == "Пр" && run.Bold && run.FontFamily == "Russian");
        Assert.Equal("Chinese", runs[^1].FontFamily);
    }

    /// <summary>未使用的无效字体代码页不阻断正文，但实际使用的未知代码页/残缺多字节必须明确报错。</summary>
    [Fact]
    public void InvalidCodePageAndIncompleteBytesFailExplicitly()
    {
        Assert.Equal("safe", RichTextPlainTextConverter.FromRtf(@"{\rtf1{\fonttbl{\f9\cpg99999 Invalid;}}safe}"));
        foreach (string rtf in new[] { @"{\rtf1\ansicpg99999 \'80}", @"{\rtf1\ansicpg936 \'d6}", @"{\rtf1\ansicpg932 \'95{\b \\}}",
            @"{\rtf1\ansicpg999999999999999999999 \'80}", @"{\rtf1{\fonttbl{\f0\cpg-1 Invalid;}}\'80}",
            @"{\rtf1{\fonttbl{\f0\cpg999999999999999999 Invalid;}}\'80}" })
        {
            var error = Assert.Throws<ReportLayoutException>(() => RichTextPlainTextConverter.FromRtf(rtf));
            Assert.Contains("代码页", error.Message); Assert.NotNull(error.InnerException);
        }
    }

    /// <summary>实际FRX模板加载、布局和Office输出均消费已解码正文，原RTF字节表示无损写回。</summary>
    [Fact]
    public async Task FrxLegacyEncodedBodyReachesLayoutAndExport()
    {
        FrxReportTemplateSerializer serializer = new();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-codepages.frx"));
        var report = await serializer.ReadAsync(input, new()); var source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]);
        string original = source.Content;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer() });
        var component = Assert.Single(layout.Pages[0].Bands[0].Components);
        var content = Assert.IsType<RichTextLayoutContent>(component.Content);
        Assert.Equal("中文\nПривет\n日本", RichTextPlainTextConverter.ToPlainText(content)); Assert.Equal(3, content.MeasuredLines!.Count);
        Assert.True(component.Bounds.Height > source.Height); Assert.Equal(original, source.Content);
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        foreach (string text in new[] { "中文", "Привет", "日本" }) Assert.Contains(text, html);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(word.Content);
        using (ZipArchive package = new(new MemoryStream(word.Content)))
        {
            using var body = package.GetEntry("word/document.xml")!.Open();
            Assert.Equal("中文Привет日本", string.Concat(XDocument.Load(body).Descendants(XName.Get("t", "http://schemas.openxmlformats.org/wordprocessingml/2006/main")).Select(node => node.Value)));
        }
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(excel.Content);
        using (ZipArchive package = new(new MemoryStream(excel.Content)))
        {
            using var sheet = package.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            Assert.Equal("中文\nПривет\n日本", string.Concat(XDocument.Load(sheet).Descendants(XName.Get("t", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Select(node => node.Value)));
        }
        await using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        Assert.Equal(original, Assert.Single(XDocument.Load(saved).Descendants("RichObject")).Attribute("Text")?.Value);
    }
}

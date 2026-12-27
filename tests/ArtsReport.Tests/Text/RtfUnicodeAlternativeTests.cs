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

/// <summary>RTF的upr双分支选择Unicode，不能重复输出ANSI后备，也不能复活被忽略的目标。</summary>
public sealed class RtfUnicodeAlternativeTests
{
    /// <summary>正文、嵌套分支、独立ud及空Unicode正文均由唯一词法管线选择，保留实际字符顺序。</summary>
    [Theory]
    [InlineData(@"{\rtf1 A{\upr{fallback}{\*\ud \u20013?\u25991?}}B}", "A中文B")]
    [InlineData(@"{\rtf1{\upr{fallback}{\*\ud }}}", "")]
    [InlineData(@"{\rtf1{\upr{outer}{\*\ud X{\upr{inner}{\*\ud Y}}Z}}}", "XYZ")]
    [InlineData(@"{\rtf1{\upr{\ansicpg99999 \'80}{\*\ud good}}}", "good")]
    [InlineData(@"{\rtf1{\upr{\bin3 }{}}{\*\ud good}}}", "good")]
    [InlineData(@"{\rtf1{\*\ud\uc0\u20013\u25991}}", "中文")]
    [InlineData(@"{\rtf1{\upr{fallback}{\*\ud \u-10179?\u-8704?}}}", "😀")]
    [InlineData(@"{\rtf1 X{\*\comment{\upr{bad}{\*\ud secret}}}Y}", "XY")]
    [InlineData(@"{\rtf1 X{\*\unknown\ud secret}Y}", "XY")]
    [InlineData(@"{\rtf1{\upr{\par wrong}{\*\ud A\par\par B\par}}}", "A\n\nB")]
    [InlineData(@"{\rtf1{\upr{bad}{\*\ud\uc0\u65}}\u66?}", "AB")]
    public void SelectsUnicodeWithoutRevivingIgnoredContent(string rtf, string expected)
    {
        Assert.Equal(expected, RichTextPlainTextConverter.FromRtf(rtf));
        Assert.Equal(expected, string.Concat(RichTextPlainTextConverter.ParseRtfRuns(rtf).Select(run => run.Text)));
    }

    /// <summary>Unicode分支恢复进入前的样式，忽略分支的字号/粗体不能泄漏，选中分支自己的样式仍生效。</summary>
    [Fact]
    public void SelectedBranchKeepsStylesAndRestoresScope()
    {
        var runs = RichTextPlainTextConverter.ParseRtfRuns(@"{\rtf1\fs24 A{\upr{\fs72\b wrong}{\*\ud{\fs36\i U}}}B}");
        Assert.Equal(new[] { "A", "U", "B" }, runs.Select(run => run.Text));
        Assert.Equal(new[] { 12d, 18d, 12d }, runs.Select(run => run.FontSize!.Value));
        Assert.True(runs[1].Italic); Assert.All(runs, run => Assert.False(run.Bold)); Assert.False(runs[^1].Italic);
    }

    /// <summary>fonttbl本身忽略正文但主名称可读取，Unicode分支不能被该忽略标记误丢弃。</summary>
    [Fact]
    public void FontNamesUseUnicodeBranchButIgnoreAlternateDestinations()
    {
        const string rtf = @"{\rtf1{\fonttbl{\f0 {\upr{FallbackFont}{\*\ud \u23435?\u20307?}}{\*\falt{\*\ud Wrong}};}}\f0 X}";
        var run = Assert.Single(RichTextPlainTextConverter.ParseRtfRuns(rtf)); Assert.Equal("宋体", run.FontFamily); Assert.Equal("X", run.Text);
    }

    /// <summary>分支可包住完整字体定义；ANSI分支定义不能覆盖选中Unicode分支的同一字体索引。</summary>
    [Fact]
    public void OnlySelectedBranchDefinesFonts()
    {
        const string rtf = @"{\rtf1{\fonttbl{\upr{\f0 Wrong;}{\*\ud{\f0 Arial;}}}}\f0 X}";
        var run = Assert.Single(RichTextPlainTextConverter.ParseRtfRuns(rtf)); Assert.Equal("Arial", run.FontFamily); Assert.Equal("X", run.Text);
    }

    /// <summary>缺失或伪造的Unicode分支明确诊断，不能静默输出ANSI后备或吞掉数据。</summary>
    [Theory]
    [InlineData(@"{\rtf1{\upr{fallback}}}")]
    [InlineData(@"{\rtf1{\upr{fallback}{not Unicode}}}")]
    [InlineData(@"{\rtf1{\upr{fallback}{\*\unknown\ud hidden}}}")]
    [InlineData(@"{\rtf1{\upr{fallback}{\*\ud good}{extra}}}")]
    [InlineData(@"{\rtf1{\upr{fallback}{\*\unknown hidden")]
    public void MalformedAlternativeFailsExplicitly(string rtf) => Assert.Contains("upr", Assert.Throws<ReportLayoutException>(() => RichTextPlainTextConverter.FromRtf(rtf)).Message);

    /// <summary>真实FRX两种分页只求值一次，Office与HTML不输出ANSI副本，源模板仍无损保存两分支。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnicodeSelectionReachesPaginationAndOfficeWithoutReevaluation(bool oldStyle)
    {
        FrxReportTemplateSerializer serializer = new();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-unicode-alternatives.frx"));
        var report = await serializer.ReadAsync(input, new()); var source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]);
        string original = source.Content; source.OldBreakStyle = oldStyle;
        var whole = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer() });
        var content = Assert.IsType<RichTextLayoutContent>(whole.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal("中文\nSecond", RichTextPlainTextConverter.ToPlainText(content)); Assert.Equal(2, content.MeasuredLines!.Count);
        report.Pages[0].Settings.Height = content.MeasuredLines[0].Height + .01;
        int evaluations = 0; source.Expression = "[Rtf]";
        var paged = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new SkiaReportTextMeasurer(), EvaluateExpression = (_, _) => { evaluations++; return original; } });
        Assert.Equal(1, evaluations); Assert.Equal(2, paged.Pages.Count);
        var parts = paged.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<RichTextLayoutContent>(component.Content)).ToArray();
        Assert.Equal("中文\nSecond", string.Join("\n", parts.Select(RichTextPlainTextConverter.ToPlainText)));
        Assert.All(parts.SelectMany(part => part.MeasuredLines!).SelectMany(line => line.Runs), run => Assert.Equal("Arial", run.FontFamily));
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = paged })).Content);
        Assert.Contains("中文", html); Assert.Contains("Second", html); Assert.DoesNotContain("Wrong", html); Assert.DoesNotContain("FallbackFont", html);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = paged }); DocxExportTests.AssertValid(word.Content);
        using (ZipArchive package = new(new MemoryStream(word.Content)))
        {
            using var body = package.GetEntry("word/document.xml")!.Open();
            Assert.Equal("中文Second", string.Concat(XDocument.Load(body).Descendants(XName.Get("t", "http://schemas.openxmlformats.org/wordprocessingml/2006/main")).Select(node => node.Value)));
        }
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = paged }); XlsxSchemaValidationTests.AssertValid(excel.Content);
        using (ZipArchive package = new(new MemoryStream(excel.Content)))
        {
            var sheets = package.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
            var texts = sheets.Select(entry => { using var body = entry.Open(); return string.Concat(XDocument.Load(body)
                .Descendants(XName.Get("t", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Select(node => node.Value)); });
            Assert.Equal("中文Second", string.Concat(texts));
        }
        await using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        Assert.Equal(original, Assert.Single(XDocument.Load(saved).Descendants("RichObject")).Attribute("Text")?.Value); Assert.Equal(original, source.Content);
    }
}

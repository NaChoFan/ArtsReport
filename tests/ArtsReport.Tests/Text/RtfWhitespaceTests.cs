using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Rendering;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ArtsReport.Tests.Text;

/// <summary>RTF正文空白与段落终止语义；不能以Trim或连续换行归一化来修饰显示内容。</summary>
public sealed class RtfWhitespaceTests
{
    /// <summary>纯文本与样式解析应共享正文字符，最后par终止当前段落，而line始终是显式行内换行。</summary>
    [Theory]
    [InlineData(@"{\rtf1  A  }", " A  ")]
    [InlineData(@"{\rtf1   }", "  ")]
    [InlineData(@"{\rtf1 \tab A\tab}", "\tA\t")]
    [InlineData(@"{\rtf1 \~A\~}", "\u00a0A\u00a0")]
    [InlineData(@"{\rtf1 \par A}", "\nA")]
    [InlineData(@"{\rtf1 A\par\par B}", "A\n\nB")]
    [InlineData(@"{\rtf1 A\par\par}", "A\n")]
    [InlineData(@"{\rtf1 A\par}", "A")]
    [InlineData(@"{\rtf1 A\line}", "A\n")]
    [InlineData(@"{\rtf1 A\line\line}", "A\n\n")]
    [InlineData(@"{\rtf1 A\line\par}", "A\n")]
    [InlineData(@"{\rtf1 A\par  }", "A\n ")]
    [InlineData(@"{\rtf1 \par\par}", "\n")]
    [InlineData(@"{\rtf1 \par{\*\comment ignored}}", "")]
    [InlineData(" \r\n{\\rtf1 \r\n A\r\n B } \r\n", " A B ")]
    [InlineData(@"{\rtf1 A} {not part of the document}", "A")]
    [InlineData(@"{\rtf1 \lquote A\rquote\ldblquote B\rdblquote}", "‘A’“B”")]
    public void BodyWhitespaceIsNotTrimmedOrCollapsed(string rtf, string expected)
    {
        Assert.Equal(expected, RichTextPlainTextConverter.FromRtf(rtf));
        Assert.Equal(expected, string.Concat(RichTextPlainTextConverter.ParseRtfRuns(rtf).Select(run => run.Text)));
    }

    /// <summary>只有空白的样式段仍有布局意义，前导空段和末尾空段保留各自字号。</summary>
    [Fact]
    public void EmptyParagraphsKeepTheirCharacterStyle()
    {
        const string rtf = @"{\rtf1\fs24\par A\par{\fs48\par}}";
        var lines = RichTextVisualLineBuilder.Build(new() { Content = rtf, IsRtf = true }, 100,
            runs => new() { Width = string.Concat(runs.Select(run => run.Text)).Length,
                Height = runs.Select(run => run.FontSize ?? 10).DefaultIfEmpty(10).Max() });
        Assert.Equal(new[] { "", "A", "" }, lines.Select(line => string.Concat(line.Runs.Select(run => run.Text))));
        Assert.Equal(new[] { 12d, 12d, 24d }, lines.Select(line => line.Height));
    }

    /// <summary>共用解析后纯文本也会读取颜色表，过大通道必须沿用255上限而不是整数溢出。</summary>
    [Fact]
    public void ExcessiveColorChannelCannotBreakPlainTextExtraction()
    {
        const string rtf = @"{\rtf1{\colortbl;\red99999999999999999999\green256\blue0;}\cf1 A}";
        Assert.Equal("A", RichTextPlainTextConverter.FromRtf(rtf));
        Assert.Equal("#FFFF00", Assert.Single(RichTextPlainTextConverter.ParseRtfRuns(rtf)).Foreground);
    }

    /// <summary>实际FRX读写、Skia增高/分页及可编辑Office包中保留空段和正文两端空格，不重写源RTF。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FrxWhitespaceSurvivesLayoutPaginationAndOffice(bool oldStyle)
    {
        FrxReportTemplateSerializer serializer = new();
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-richtext-whitespace.frx"));
        var report = await serializer.ReadAsync(input, new());
        var source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[0]);
        source.OldBreakStyle = oldStyle; string original = source.Content; double originalHeight = source.Height;
        ReportLayoutOptions options = new() { TextMeasurer = new SkiaReportTextMeasurer() };
        var whole = await new ReportLayoutEngine().LayoutAsync(report, options);
        var component = Assert.Single(whole.Pages[0].Bands[0].Components);
        var measured = Assert.IsType<RichTextLayoutContent>(component.Content).MeasuredLines!;
        Assert.Equal(3, measured.Count); Assert.Equal(component.Bounds.Height, measured.Sum(line => line.Height), 6);
        Assert.Equal("\n H  \n", RichTextPlainTextConverter.ToPlainText(Assert.IsType<RichTextLayoutContent>(component.Content)));
        report.Pages[0].Settings.Height = measured.Take(2).Sum(line => line.Height) + .01;
        var paged = await new ReportLayoutEngine().LayoutAsync(report, options); Assert.Equal(2, paged.Pages.Count);
        var contents = paged.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(item => Assert.IsType<RichTextLayoutContent>(item.Content)).ToArray();
        Assert.Equal("\n H  \n", string.Join("\n", contents.Select(RichTextPlainTextConverter.ToPlainText)));
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = paged })).Content);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "class=\"rtf-measured-line\"").Count); Assert.Contains("> H  <", html);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = paged }); DocxExportTests.AssertValid(word.Content);
        using (ZipArchive package = new(new MemoryStream(word.Content)))
        {
            using var body = package.GetEntry("word/document.xml")!.Open(); XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var boxes = XDocument.Load(body).Descendants(ns + "txbxContent").ToArray();
            Assert.Equal("\n H  \n", string.Join("\n", boxes.Select(box => string.Concat(box.Descendants().Where(node => node.Name == ns + "t" || node.Name == ns + "br")
                .Select(node => node.Name.LocalName == "br" ? "\n" : node.Value)))));
            Assert.All(boxes.SelectMany(box => box.Descendants(ns + "t")), text => Assert.Equal("preserve", text.Attribute(XNamespace.Xml + "space")?.Value));
        }
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = paged }); XlsxSchemaValidationTests.AssertValid(excel.Content);
        using (ZipArchive package = new(new MemoryStream(excel.Content)))
        {
            var sheets = package.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
            var texts = sheets.Select(entry => { using var body = entry.Open(); return string.Concat(XDocument.Load(body)
                .Descendants(XName.Get("t", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Select(node => node.Value)); });
            Assert.Equal("\n H  \n", string.Join("\n", texts));
        }
        await using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        Assert.Equal(original, Assert.Single(XDocument.Load(saved).Descendants("RichObject")).Attribute("Text")?.Value);
        Assert.Equal(original, source.Content); Assert.Equal(originalHeight, source.Height);
    }
}

using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ArtsReport.Tests.Text;

/// <summary>RTF真实视觉行必须进入布局尺寸与分页，而不是绘制时临时折行后仍使用模板占位高度。</summary>
public sealed class RichTextMeasuredLayoutTests
{
    private const string Rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0\fs36 HHHH}";

    /// <summary>窄RTF实际为四行，CanGrow必须扩到真实行高，源模板高度不得改变。</summary>
    [Fact]
    public async Task RtfCanGrowUsesMeasuredVisualHeight()
    {
        RichTextObject source = new() { Content = Rtf, IsRtf = true, IsHtml = false, Width = 8, Height = 1, CanGrow = true };
        var layout = await Layout(source, new SkiaReportTextMeasurer());
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        Assert.True(component.Bounds.Height > 20, $"四行RTF没有增高：{component.Bounds.Height}");
        Assert.Equal(1, source.Height);
        var content = Assert.IsType<RichTextLayoutContent>(component.Content);
        Assert.Equal(4, content.MeasuredLines!.Count);
        Assert.Equal(component.Bounds.Height, content.MeasuredLines.Sum(line => line.Height), 6);
    }

    /// <summary>增高和收缩分别受源开关约束，不能把真实测量误当作总是覆盖设计高度。</summary>
    [Theory]
    [InlineData(true, false, 1d, 12d)] [InlineData(false, true, 40d, 12d)]
    [InlineData(false, false, 1d, 1d)] [InlineData(true, false, 40d, 40d)] [InlineData(false, true, 1d, 1d)]
    public async Task HeightPolicyPreservesSourceIntent(bool grow, bool shrink, double original, double expected)
    {
        RichTextObject source = new() { Content = Rtf, IsRtf = true, Width = 8, Height = original, CanGrow = grow, CanShrink = shrink };
        Probe provider = new((_, _) => Lines());
        var layout = await Layout(source, provider);
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        Assert.Equal(expected, component.Bounds.Height, 6); Assert.Equal(original, source.Height); Assert.Equal(1, provider.Calls);
    }

    /// <summary>RTF真实增高/收缩应进入既有ShiftMode传播，不只改变自身矩形；后续对象保留设计间距。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task MeasuredHeightMovesFollowingComponents(bool grow)
    {
        double original = grow ? 1 : 40;
        RichTextObject source = new() { Name = "rich", Content = Rtf, IsRtf = true, Height = original, Width = 8, CanGrow = grow, CanShrink = !grow };
        TextObject following = new() { Name = "following", Text = "tail", Top = original + 2, Height = 2, ShiftMode = ReportComponentShiftMode.Always };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 1, Components = [source, following] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Probe((_, _) => Lines()) });
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        var rich = Assert.Single(components.Where(component => component.SourceName == "rich"));
        var after = Assert.Single(components.Where(component => component.SourceName == "following"));
        Assert.Equal(12, rich.Bounds.Height, 6); Assert.Equal(rich.Bounds.Bottom + 2, after.Bounds.Top, 6);
        Assert.Equal(original, source.Height); Assert.Equal(original + 2, following.Top);
    }

    /// <summary>真实行高分页时仍保留RTF样式，旧模式只在显式段落处分片，所有输出不能每页重复完整原文。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task PaginationPreservesMeasuredStylesAndDoesNotReevaluate(bool oldStyle)
    {
        var originalLines = Lines(); int evaluated = 0;
        RichTextObject source = new() { Content = Rtf, Expression = "[Rtf]", IsRtf = true, IsHtml = false,
            Width = 8, Height = 1, CanGrow = true, CanBreak = true, OldBreakStyle = oldStyle, FontFamily = "Arial", FontSize = 18 };
        Probe provider = new((content, style) => { Assert.Equal(Rtf, content.Content); Assert.Equal(18, style.FontSize); return originalLines; });
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = 100, Height = 9.01, LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0 },
            Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 1, CanBreak = true, Components = [source] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = provider, EvaluateExpression = (_, _) => { evaluated++; return Rtf; } });
        Assert.Equal(2, layout.Pages.Count); Assert.Equal(1, evaluated); Assert.Equal(1, provider.Calls);
        var parts = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        Assert.Equal(oldStyle ? 2 : 3, Assert.IsType<RichTextLayoutContent>(parts[0].Content).MeasuredLines!.Count);
        var contents = parts.Select(part => Assert.IsType<RichTextLayoutContent>(part.Content)).ToArray();
        Assert.All(contents, content => { Assert.True(content.IsRtf); Assert.Equal(Rtf, content.Content); });
        Assert.Equal("ABCD", string.Concat(contents.Select(content => RichTextPlainTextConverter.ToPlainText(content).Replace("\n", ""))));
        Assert.All(parts, part => Assert.True(part.Bounds.Bottom <= 9.011));
        originalLines[0].Runs[0].Text = "changed"; Assert.Equal("A", contents[0].MeasuredLines![0].Runs[0].Text);
        var html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        foreach (string letter in new[] { "A", "B", "C", "D" }) Assert.Single(Regex.Matches(html, $">{letter}<"));
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(word.Content);
        using (ZipArchive document = new(new MemoryStream(word.Content)))
        {
            using var body = document.GetEntry("word/document.xml")!.Open();
            string text = string.Concat(XDocument.Load(body).Descendants(XName.Get("t", "http://schemas.openxmlformats.org/wordprocessingml/2006/main")).Select(item => item.Value));
            Assert.Equal("ABCD", text);
        }
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(excel.Content);
        using ZipArchive package = new(new MemoryStream(excel.Content));
        string actual = string.Concat(package.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(entry =>
        {
            using var sheet = entry.Open();
            return string.Concat(XDocument.Load(sheet).Descendants(XName.Get("t", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Select(text => text.Value));
        }));
        foreach (char letter in "ABCD") Assert.Equal(1, actual.Count(value => value == letter));
    }

    /// <summary>旧宿主不实现新能力、或明确关闭RTF转换时，不强行引入本机字体或新高度规则。</summary>
    [Fact]
    public async Task LegacyAndDisabledConversionKeepExistingBehavior()
    {
        RichTextObject source = new() { Content = Rtf, IsRtf = true, Height = 1, CanGrow = true };
        var legacy = await Layout(source, null);
        Assert.Null(Assert.IsType<RichTextLayoutContent>(legacy.Pages[0].Bands[0].Components[0].Content).MeasuredLines);
        source.ConvertRichText = false;
        Probe provider = new((_, _) => throw new InvalidOperationException("不应调用"));
        var disabled = await Layout(source, provider); Assert.Equal(0, provider.Calls);
        Assert.Equal(1, disabled.Pages[0].Bands[0].Components[0].Bounds.Height);
    }

    /// <summary>空集合、非法高度、逆序段落、空片段及总和溢出不能进入分页几何。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public async Task InvalidProviderSnapshotsAreRejected(int invalid)
    {
        var lines = Lines();
        switch (invalid)
        {
            case 0: lines.Clear(); break;
            case 1: lines[0].Height = 0; break;
            case 2: lines[0].Height = double.NaN; break;
            case 3: lines[1].ParagraphIndex = -1; break;
            case 4: lines[0].Runs = null!; break;
            case 5: lines[0].Height = double.MaxValue; lines[1].Height = double.MaxValue; break;
            case 6: lines[0].Runs[0].Text = "A\nB"; break;
            case 7: lines[0].Runs[0] = null!; break;
            case 8: lines = null!; break;
        }
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(new() { IsRtf = true, Content = Rtf }, new Probe((_, _) => lines)));
    }

    /// <summary>测量器的取消和异常必须传出，不能返回旧高度伪造成功。</summary>
    [Fact]
    public async Task ProviderCancellationAndFailureRemainVisible()
    {
        using CancellationTokenSource cancellation = new();
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Components = [new RichTextObject { IsRtf = true, Content = Rtf }] }] }] };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        { TextMeasurer = new Probe((_, _) => { cancellation.Cancel(); return Lines(); }) }, cancellation.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Layout(new() { IsRtf = true, Content = Rtf }, new Probe((_, _) => throw new InvalidOperationException("测量失败"))));
    }

    /// <summary>已有快照再进入Skia入口仍保持布局行距和段落，返回独立副本，不重排成原始完整RTF。</summary>
    [Fact]
    public void PreparedSnapshotKeepsFixedLineAdvances()
    {
        RichTextLayoutContent content = new() { Content = Rtf, IsRtf = true, MeasuredLines = Lines() };
        var result = new SkiaReportTextMeasurer().MeasureRichText(content, new() { Bounds = new(0, 0, 1, 1), FontSize = 18 });
        Assert.Equal(4, result.Count); Assert.All(result, line => Assert.Equal(3, line.Height));
        Assert.Equal(new[] { 0, 0, 1, 1 }, result.Select(line => line.ParagraphIndex));
        result[0].Runs[0].Text = "changed"; Assert.Equal("A", content.MeasuredLines[0].Runs[0].Text);
    }

    private static List<RichTextMeasuredLine> Lines() => Enumerable.Range(0, 4).Select(index => new RichTextMeasuredLine
    { Height = 3, ParagraphIndex = index / 2, Runs = [new() { Text = ((char)('A' + index)).ToString(), FontFamily = "Arial", FontSize = 6,
        Foreground = index % 2 == 0 ? "#ff0000" : "#0000ff", Bold = index % 2 == 0, Underline = true }] }).ToList();

    private sealed class Probe(Func<RichTextLayoutContent, LayoutComponent, IReadOnlyList<RichTextMeasuredLine>> measure) : IReportRichTextMeasurer
    {
        internal int Calls { get; private set; }
        public double MeasureWidth(string text, LayoutComponent style) => text.Length;
        public IReadOnlyList<RichTextMeasuredLine> MeasureRichText(RichTextLayoutContent content, LayoutComponent style) { Calls++; return measure(content, style); }
    }

    private static Task<ReportLayoutDocument> Layout(RichTextObject source, IReportTextMeasurer? measurer)
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 1, Components = [source] }] }] };
        return new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = measurer });
    }
}

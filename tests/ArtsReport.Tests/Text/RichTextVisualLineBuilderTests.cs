using System.Globalization;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Text;

/// <summary>Canvas和Skia共用的样式范围算法门禁，度量回调不要求本机图形库。</summary>
public sealed class RichTextVisualLineBuilderTests
{
    /// <summary>上一行换行产生的空继承片段不能撑高有新字号正文的下一行。</summary>
    [Fact]
    public void NonEmptyContinuationReplacesBlankFontContext()
    {
        var lines = RichTextVisualLineBuilder.Build(new() { Content = @"{\rtf1\fs48 A\par\fs12 B}" }, 100,
            runs => new() { Width = string.Concat(runs.Select(run => run.Text)).Length, Height = runs.Select(run => run.FontSize ?? 10).Max() });
        Assert.Equal(new[] { 24d, 6d }, lines.Select(line => line.Height));
        Assert.Equal(6, Assert.Single(lines[1].Runs).FontSize);
    }

    /// <summary>跨字号/颜色续行保持原位置样式、空段落及序号，不能按重复文字反查源Run。</summary>
    [Fact]
    public void CrossStyleWrapKeepsParagraphsAndIndependentRuns()
    {
        const string rtf = @"{\rtf1\ansi{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}\fs24 {\cf1 HH}{\cf2\fs48\ul HH}\par\par Z}";
        RichTextLayoutContent content = new() { Content = rtf, IsRtf = true };
        var lines = RichTextVisualLineBuilder.Build(content, 4, runs => new()
        { Width = runs.Sum(run => run.Text.Length * (run.FontSize ?? 12) / 12), Height = runs.Select(run => (run.FontSize ?? 12) / 12).DefaultIfEmpty(1).Max() });
        Assert.Equal(new[] { "HHH", "H", "", "Z" }, lines.Select(Text));
        Assert.Equal(new[] { 0, 0, 1, 2 }, lines.Select(line => line.ParagraphIndex));
        var first = lines[0].Runs.Last(); var continued = Assert.Single(lines[1].Runs);
        Assert.Equal(24, continued.FontSize); Assert.Equal("#0000FF", continued.Foreground, ignoreCase: true); Assert.True(continued.Underline);
        Assert.NotSame(first, continued); first.Text = "changed"; Assert.Equal("H", continued.Text); Assert.Equal(rtf, content.Content);
    }

    /// <summary>即使格式边界位于组合字内部，折行范围仍按拼接后完整Unicode文本元素计算。</summary>
    [Fact]
    public void UnicodeElementAcrossStyleBoundaryStaysOnOneLine()
    {
        var lines = RichTextVisualLineBuilder.Build(new() { IsRtf = true, Content = @"{\rtf1 a{\b \u769?}😀X}" }, 1,
            runs => new() { Width = StringInfo.ParseCombiningCharacters(string.Concat(runs.Select(run => run.Text))).Length, Height = 1 });
        Assert.Equal(new[] { "a\u0301", "😀", "X" }, lines.Select(Text));
        Assert.Equal(2, lines[0].Runs.Count); Assert.True(lines[0].Runs[1].Bold);
    }

    /// <summary>最终行候选只度量一次，缓存局限于本次逻辑行；空行也必须得到真实继承指标。</summary>
    [Fact]
    public void FinalCandidateIsReusedAndEmptyLineIsMeasured()
    {
        int calls = 0;
        var lines = RichTextVisualLineBuilder.Build(new() { Content = @"{\rtf1 abc\par\par x}" }, 100, runs =>
        { calls++; return new() { Width = string.Concat(runs.Select(run => run.Text)).Length, Height = 2 }; });
        Assert.Equal(3, calls); Assert.Equal(3, lines.Count); Assert.Equal("", Text(lines[1]));
    }

    /// <summary>非法回调度量不能转成视觉行高度或宽度，防止浏览器/原生两端绕过布局门禁。</summary>
    [Theory]
    [InlineData(-1d, 1d)] [InlineData(double.NaN, 1d)] [InlineData(1d, 0d)] [InlineData(1d, double.PositiveInfinity)]
    public void InvalidMetricsAreRejected(double width, double height) => Assert.Throws<ReportLayoutException>(() =>
        RichTextVisualLineBuilder.Build(new() { Content = @"{\rtf1 x}" }, 10, _ => new() { Width = width, Height = height }));

    /// <summary>默认后备长度与显式零/分组恢复一致，纯文本和样式读取不能多输出问号或丢失代理对。</summary>
    [Theory]
    [InlineData(@"{\rtf1 \u20013?\u25991?}", "中文")]
    [InlineData(@"{\rtf1 \u65?{\uc0\u66}\u67?}", "ABC")]
    [InlineData(@"{\rtf1\uc2\u65ab{\uc0\u66}\u67cd}", "ABC")]
    [InlineData(@"{\rtf1 \u20013\'3fX}", "中X")]
    [InlineData(@"{\rtf1 \u-10179?\u-8704?}", "😀")]
    [InlineData(@"{\rtf1 \u65\tab B}", "AB")]
    [InlineData(@"{\rtf1 \u65\~B}", "AB")]
    [InlineData(@"{\rtf1 {\u65}B}", "AB")]
    [InlineData(@"{\rtf1 \u65{\b B}}", "AB")]
    [InlineData(@"{\rtf1 \u65\bin3 abcZ}", "AZ")]
    [InlineData("{\\rtf1 \\u65\r\n?B}", "AB")]
    public void DefaultUnicodeFallbackIsShared(string rtf, string expected)
    {
        Assert.Equal(expected, RichTextPlainTextConverter.FromRtf(rtf));
        Assert.Equal(expected, string.Concat(RichTextPlainTextConverter.ParseRtfRuns(rtf).Select(run => run.Text)));
    }

    private static string Text(RichTextVisualLine line) => string.Concat(line.Runs.Select(run => run.Text));
}

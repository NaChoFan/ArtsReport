using System.Globalization;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Text;

/// <summary>富文本需要原文范围而非字符串反查，普通与富文本必须共用完整Unicode边界。</summary>
public sealed class MeasuredTextRangeTests
{
    /// <summary>组合字、代理对、ZWJ序列及区域旗帜作为整体，所有字符按原顺序且各出现一次。</summary>
    [Theory]
    [InlineData("a\u0301😀b")] [InlineData("A👩‍💻B")] [InlineData("X🇨🇳Y")]
    public void RangesPreserveCompleteTextElements(string text)
    {
        double Measure(int start, int length) => StringInfo.ParseCombiningCharacters(text.Substring(start, length)).Length;
        var ranges = MeasuredTextLineBreaker.WrapLineRanges(text, 1, Measure);
        Assert.Equal(3, ranges.Count);
        var parts = ranges.Select(range => text[range]).ToArray(); Assert.Equal(text, string.Concat(parts));
        Assert.All(parts, part => Assert.Single(StringInfo.ParseCombiningCharacters(part)));
        Assert.Equal(parts, MeasuredTextLineBreaker.WrapLine(text, 1, candidate => StringInfo.ParseCombiningCharacters(candidate).Length));
    }

    /// <summary>相同显示字符在不同位置可有不同字号，不能仅按字符串值缓存度量或寻找范围。</summary>
    [Fact]
    public void RepeatedTextUsesOriginalRangeStyle()
    {
        const string text = "HHHH";
        double Measure(int start, int length) => Enumerable.Range(start, length).Sum(index => index < 2 ? 1 : 3);
        var ranges = MeasuredTextLineBreaker.WrapLineRanges(text, 4, Measure);
        Assert.Equal(new[] { 0..2, 2..3, 3..4 }, ranges);
    }

    /// <summary>空串、无可用宽度和超宽单元素不丢字、不产生无限空行；空白也不能被自动Trim。</summary>
    [Fact]
    public void EmptyZeroWidthOversizedAndWhitespaceRemainStable()
    {
        Assert.Equal(new[] { 0..0 }, MeasuredTextLineBreaker.WrapLineRanges(string.Empty, 1, (_, _) => throw new InvalidOperationException()));
        Assert.Equal(new[] { 0..3 }, MeasuredTextLineBreaker.WrapLineRanges("abc", 0, (_, _) => throw new InvalidOperationException()));
        const string oversized = "😀😀";
        Assert.Equal(new[] { 0..2, 2..4 }, MeasuredTextLineBreaker.WrapLineRanges(oversized, 1, (_, length) => length));
        const string whitespace = " A B ";
        var parts = MeasuredTextLineBreaker.WrapLineRanges(whitespace, 2, (_, length) => length).Select(range => whitespace[range]);
        Assert.Equal(new[] { " A", " B", " " }, parts);
    }
}

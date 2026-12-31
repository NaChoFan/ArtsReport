using ArtsReport.Printing.Core;

namespace ArtsReport.Tests.Printing;

/// <summary>页码验证与选择共用规则，覆盖只读快照、顺序/重复及整数/展开资源边界。</summary>
public sealed class PrintPageRangeTests
{
    /// <summary>空值或空白选择全部页，空文档不制造不存在的第1页。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    public void BlankRange_SelectsAllPages(string? range)
    {
        PrintPageRange.Validate(range, 3);
        Assert.Equal(new[] { 0, 1, 2 }, PrintPageRange.SelectPages(range, 3));
        PrintPageRange.Validate(range, 0);
        Assert.Empty(PrintPageRange.SelectPages(range, 0));
    }

    /// <summary>验证单页、闭区间、空白和前导零，保留原输入顺序及重复。</summary>
    [Theory]
    [InlineData("1", new[] { 0 })]
    [InlineData("1-3", new[] { 0, 1, 2 })]
    [InlineData(" 01 - 03 , 2 ", new[] { 0, 1, 2, 1 })]
    [InlineData("3,1-2,3", new[] { 2, 0, 1, 2 })]
    [InlineData("2-3,1-2", new[] { 1, 2, 0, 1 })]
    [InlineData("2-2,2", new[] { 1, 1 })]
    public void ValidRange_PreservesOrderAndRepeatedPages(string range, int[] expected)
    {
        PrintPageRange.Validate(range, 3);
        Assert.Equal(expected, PrintPageRange.SelectPages(range, 3));
    }

    /// <summary>格式错误和越界必须在校验、实际选择两个入口以相同规则拒绝。</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("3-1")]
    [InlineData("4")]
    [InlineData("1,,2")]
    [InlineData(",1")]
    [InlineData("1,")]
    [InlineData("1-")]
    [InlineData("1-2-3")]
    [InlineData("abc")]
    [InlineData("+1")]
    [InlineData("1.0")]
    [InlineData("1;2")]
    [InlineData("1，2")]
    [InlineData("2147483648")]
    [InlineData("2-2147483648")]
    [InlineData("1e1")]
    [InlineData("١")]
    public void InvalidRange_IsRejectedByBothEntrypoints(string range)
    {
        Assert.Throws<ArgumentException>(() => PrintPageRange.Validate(range, 3));
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages(range, 3));
    }

    /// <summary>字符上限包含空白，合法的边界长度前导零仍按十进制解释。</summary>
    [Fact]
    public void TextLimit_IncludesWhitespace_AndAllowsLeadingZeroBoundary()
    {
        string boundary = new('0', PrintPageRange.MaximumTextLength - 1);
        Assert.Equal(new[] { 0 }, PrintPageRange.SelectPages(boundary + "1", 3));
        foreach (string invalid in new[] { new string('1', 1025), new string(' ', 1025) })
        {
            Assert.Throws<ArgumentException>(() => PrintPageRange.Validate(invalid, 3));
            Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages(invalid, 3));
        }
    }

    /// <summary>巨大合法范围可只验证；展开前拒绝超限并正确处理最大整数页码。</summary>
    [Fact]
    public void Validation_DoesNotExpandHugeIntervals_AndSelectionRejectsBeforeExpansion()
    {
        PrintPageRange.Validate("1-2147483647", int.MaxValue);
        PrintPageRange.Validate(null, int.MaxValue);
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages("1-2147483647", int.MaxValue));
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages(null, int.MaxValue));
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages("1-2147483647,1-2147483647", int.MaxValue));
        Assert.Equal(new[] { int.MaxValue - 2, int.MaxValue - 1 }, PrintPageRange.SelectPages("2147483646-2147483647", int.MaxValue));
    }

    /// <summary>重复位置也消耗展开额度，调用方显式提高额度仍受总硬上限约束。</summary>
    [Fact]
    public void RepeatedSelections_CountTowardResourceLimit()
    {
        Assert.Equal(new[] { 0, 1, 2 }, PrintPageRange.SelectPages("1-3", 3, 3));
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages("1-3,1", 3, 3));
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages(null, 10001));
        IReadOnlyList<int> permitted = PrintPageRange.SelectPages(null, 100000, 100000);
        Assert.Equal(100000, permitted.Count);
        Assert.Equal(99999, permitted[^1]);
    }

    /// <summary>非法资源配置不能绕过结果集合大小保护。</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(100001)]
    [InlineData(int.MaxValue)]
    public void InvalidExpansionLimit_IsRejected(int limit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PrintPageRange.SelectPages("1", 1, limit));

    /// <summary>总页数不能为负，空文档不能指定非空页码。</summary>
    [Fact]
    public void InvalidPageCounts_AndExplicitSelectionOnEmptyDocument_AreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PrintPageRange.Validate(null, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PrintPageRange.SelectPages(null, -1));
        Assert.Throws<ArgumentException>(() => PrintPageRange.Validate("1", 0));
        Assert.Throws<ArgumentException>(() => PrintPageRange.SelectPages("1", 0));
    }

    /// <summary>返回结果是真正只读的独立集合，不能经IList强转修改后续打印意图。</summary>
    [Fact]
    public void Selection_IsReadOnly_AndCannotChangeAnotherCall()
    {
        IReadOnlyList<int> first = PrintPageRange.SelectPages("2,1", 2);
        IList<int> mutableView = Assert.IsAssignableFrom<IList<int>>(first);
        Assert.True(mutableView.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => mutableView[0] = 99);
        Assert.Equal(new[] { 1, 0 }, first);
        Assert.Equal(new[] { 1, 0 }, PrintPageRange.SelectPages("2,1", 2));
    }
}

using ArtsReport.Avalonia.Preview;
using ArtsReport.Printing.Core;

namespace ArtsReport.Tests.Printing;

/// <summary>用合成队列核对跨平台预览的目标与份数，不访问操作系统打印服务。</summary>
public sealed class PrinterSelectionTests
{
    /// <summary>已指定但不可用的设备不能回落到默认队列，手动改选后才可提交。</summary>
    [Fact]
    public void MissingPreferredQueueRequiresExplicitSelection()
    {
        PrinterInfo[] printers = [new() { Name = "甲", IsDefault = true }, new() { Name = "乙" }];
        PrinterSelection selection = new("整单", printers, "丙");
        Assert.True(selection.ShowMissingTarget);
        Assert.Null(selection.Selected);
        Assert.False(selection.CanConfirm);
        Assert.Throws<InvalidOperationException>(() => selection.Read());
        selection.Selected = "乙";
        selection.Copies = "99";
        var options = selection.Read();
        Assert.Equal("乙", options.PrinterName);
        Assert.Equal(99, options.Copies);
        selection.Selected = "未知设备";
        Assert.False(selection.CanConfirm);
        Assert.Throws<InvalidOperationException>(() => selection.Read());
    }

    /// <summary>没有首选目标时可预选默认队列，非法份数不能沿用先前的有效输入。</summary>
    /// <param name="text">编辑中的份数。</param>
    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("1.2")]
    [InlineData("100")]
    public void InvalidCopiesNeverReusePreviousSelection(string text)
    {
        PrinterSelection selection = new("断打", [new() { Name = "甲", IsDefault = true }], null);
        Assert.Equal(1, selection.Read().Copies);
        selection.Copies = text;
        Assert.False(selection.CanConfirm);
        Assert.Throws<InvalidOperationException>(() => selection.Read());
    }

    /// <summary>无设备或全部队列名无效时给出可执行的下一步。</summary>
    [Fact]
    public void EmptyQueueListStopsBeforeConfirmation()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new PrinterSelection("整单", [], null));
        Assert.Contains("添加队列", error.Message);
    }
}

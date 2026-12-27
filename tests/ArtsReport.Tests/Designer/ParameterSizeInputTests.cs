using System.Reflection;
using ArtsReport.Designer.WebAssembly.Components;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>验证参数长度编辑边界，非法文本不能触发上层编辑事务。</summary>
public sealed class ParameterSizeInputTests
{
    /// <summary>无效、清空、越界或未改变的值不提交；有效长度及MAX约定必须准确提交。</summary>
    [Theory]
    [InlineData("-2", null, true)]
    [InlineData("2147483648", null, true)]
    [InlineData("1.5", null, true)]
    [InlineData("", null, true)]
    [InlineData("abc", null, true)]
    [InlineData("0", null, false)]
    [InlineData("-1", -1, false)]
    [InlineData(" 255 ", 255, false)]
    [InlineData("2147483647", int.MaxValue, false)]
    public async Task SizeEditorOnlyCommitsValidChanges(string text, int? expected, bool invalid)
    {
        int? committed = null;
        ParameterSizeInput input = new();
        typeof(ParameterSizeInput).GetProperty(nameof(ParameterSizeInput.ValueChanged))!.SetValue(input,
            EventCallback.Factory.Create<int>(new object(), value => committed = value));
        await (Task)typeof(ParameterSizeInput).GetMethod("CommitAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(input, [new ChangeEventArgs { Value = text }])!;
        Assert.Equal(expected, committed);
        object? error = typeof(ParameterSizeInput).GetField("_error", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(input);
        Assert.Equal(invalid, error is not null);
    }
}

using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>留白编辑器提交副本、清除与非法输入不提交的生产回调门禁，不替代真实浏览器输入验收。</summary>
public sealed class ReportPaddingEditorTests
{
    /// <summary>编辑只发送独立完整副本，不修改父模型其他边；清除发送null而非四个零。</summary>
    [Fact]
    public async Task EditingSendsCopyAndClearSendsNull()
    {
        ReportPadding source = new() { Left = 1, Top = 2, Right = 3, Bottom = 4 }; ReportPadding? sent = null; int calls = 0;
        var editor = Create(source, value => { sent = value; calls++; });
        await Invoke(editor, "EditAsync", new ChangeEventArgs { Value = "5" }, nameof(ReportPadding.Left));
        Assert.Equal(1, calls); Assert.NotNull(sent); Assert.NotSame(source, sent); Assert.Equal(5, sent.Left); Assert.Equal(1, source.Left); Assert.Equal(4, sent.Bottom);
        await Invoke(editor, "ToggleAsync", new ChangeEventArgs { Value = false }); Assert.Equal(2, calls); Assert.Null(sent); Assert.Equal(1, source.Left);
    }

    /// <summary>开启从未指定创建明确的零留白，不能直接修改传入的参数状态。</summary>
    [Fact]
    public async Task EnableCreatesExplicitZeroPadding()
    {
        ReportPadding? sent = null; int calls = 0; var editor = Create(null, value => { sent = value; calls++; });
        await Invoke(editor, "ToggleAsync", new ChangeEventArgs { Value = true });
        Assert.Equal(1, calls); Assert.NotNull(sent); Assert.Equal(0, sent.Left + sent.Right + sent.Top + sent.Bottom);
    }

    /// <summary>非法数值不提交，也不能污染传入父模型。</summary>
    [Theory]
    [InlineData("-1")] [InlineData("NaN")] [InlineData("Infinity")]
    public async Task InvalidValuesNeverReachParent(string value)
    {
        ReportPadding source = new() { Left = 1 }; int calls = 0; var editor = Create(source, _ => calls++);
        await Invoke(editor, "EditAsync", new ChangeEventArgs { Value = value }, nameof(ReportPadding.Left));
        Assert.Equal(0, calls); Assert.Equal(1, source.Left);
    }

    private static ReportPaddingEditor Create(ReportPadding? value, Action<ReportPadding?> changed)
    {
        ReportPaddingEditor editor = new();
        ParameterView.FromDictionary(new Dictionary<string, object?> { ["Value"] = value,
            ["ValueChanged"] = EventCallback.Factory.Create(new object(), changed) }).SetParameterProperties(editor);
        return editor;
    }
    private static Task Invoke(ReportPaddingEditor editor, string method, params object[] args)
        => (Task)typeof(ReportPaddingEditor).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, args)!;
}

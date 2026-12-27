using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>相同表达式/行源不足以授权旧草稿；统一fx必须绑定真实选择，不依赖父面板是否已经重绘。</summary>
public sealed class ExpressionDraftSelectionTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Set(object target, string name, object? value) => target.GetType().GetProperty(name, Flags)!.SetValue(target, value);
    private static object? Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Flags)!.Invoke(target, args);
    private static object? Field(object target, string name) => target.GetType().GetField(name, Flags)!.GetValue(target);

    private static (DesignerState State, ExpressionEditor Editor, Action Change) Create(string kind, Action<string> commit)
    {
        DesignerState state = new(); var page = state.Report.Pages[0]; page.Bands.Clear();
        TextObject first = new() { Expression = "1" }, second = new() { Expression = "1" };
        TableCell a = new() { Expression = "1" }, b = new() { Expression = "1" };
        TableObject table = new() { Rows = [new() { Cells = [a, b] }] };
        ReportBand band = new() { Kind = ReportBandKind.Data, Components = [first, second, table] };
        ReportBand other = new() { Kind = ReportBandKind.Data }; page.Bands.Add(band); page.Bands.Add(other); state.SelectBand(band);
        if (kind.StartsWith("cell", StringComparison.Ordinal)) state.SelectTableCell(table, a);
        else if (!kind.StartsWith("band", StringComparison.Ordinal) && !kind.StartsWith("page", StringComparison.Ordinal)) state.SelectComponent(first);
        ExpressionEditor editor = new(); Set(editor, "State", state); Set(editor, "Value", "1");
        Set(editor, "ValueChanged", EventCallback.Factory.Create(new object(), commit));
        Action change = kind switch
        {
            "component" => () => state.SelectComponent(second),
            "componentRemoved" => () => band.Components.Remove(first),
            "componentMoved" => () => { band.Components.Remove(first); other.Components.Add(first); },
            "cell" => () => state.SelectTableCell(table, b),
            "cellRemoved" => () => table.Rows[0].Cells.Remove(a),
            "band" => () => state.SelectBand(other),
            "bandRemoved" => () => page.Bands.Remove(band),
            "pageRemoved" => () => state.Report.Pages.Remove(page),
            _ => () => { },
        };
        return (state, editor, change);
    }

    /// <summary>无参数重绘也必须拒绝迟到应用；同值新对象和残留但已脱离报告的对象均不能通过。</summary>
    [Theory]
    [InlineData("component")][InlineData("componentRemoved")][InlineData("cell")][InlineData("cellRemoved")]
    [InlineData("band")][InlineData("bandRemoved")][InlineData("pageRemoved")][InlineData("componentMoved")]
    public async Task ApplyRejectsStaleSelectionWithoutRerender(string kind)
    {
        int commits = 0; var (state, editor, change) = Create(kind, _ => commits++);
        Call(editor, "Open"); Call(editor, "EditDraft", new ChangeEventArgs { Value = "2" });
        change();
        string before = await state.CaptureSavePointAsync(); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(0, commits); Assert.Null(Field(editor, "_draft"));
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>实际参数生命周期也撤下旧草稿和样例，不等用户再次点击应用。</summary>
    [Theory]
    [InlineData("component")][InlineData("cell")][InlineData("band")]
    public void ParameterLifecycleDropsStaleSelection(string kind)
    {
        var (_, editor, change) = Create(kind, _ => throw new InvalidOperationException("不得提交"));
        Call(editor, "Open"); change(); Call(editor, "OnParametersSet"); Assert.Null(Field(editor, "_draft"));
    }

    /// <summary>选择未变时正常应用仍只通知一次；非目标重绘不会无故撤销合法草稿。</summary>
    [Fact]
    public async Task UnchangedSelectionStillCommitsOnce()
    {
        List<string> values = []; var (_, editor, _) = Create("unchanged", values.Add);
        Call(editor, "Open"); Call(editor, "EditDraft", new ChangeEventArgs { Value = "2" }); Call(editor, "OnParametersSet");
        Assert.NotNull(Field(editor, "_draft")); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(new[] { "2" }, values);
    }

    /// <summary>目标已切换时草稿归属检查立即失效，不会向旧目标提交。</summary>
    [Theory]
    [InlineData("component")][InlineData("cell")][InlineData("band")]
    public async Task SampleRejectsStaleSelection(string kind)
    {
        var (_, editor, change) = Create(kind, _ => throw new InvalidOperationException("不得提交"));
        Call(editor, "Open"); change(); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Null(Field(editor, "_draft"));
    }

    /// <summary>浏览器选区回执迟到时不再插入旧目标草稿，且不能借同值的新选中组件。</summary>
    [Fact]
    public async Task DelayedSelectionReplyCannotChangeStaleDraft()
    {
        var (_, editor, change) = Create("component", _ => throw new InvalidOperationException("不得提交"));
        DelayedSelection javascript = new(); Set(editor, "JavaScript", javascript); Call(editor, "Open");
        Task insertion = (Task)Call(editor, "InsertAsync", "99")!; change(); javascript.Reply.SetResult([0, 1]); await insertion;
        Assert.Equal("1", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
        await (Task)Call(editor, "ApplyAsync")!; Assert.Null(Field(editor, "_draft"));
    }

    private sealed class DelayedSelection : IJSRuntime
    {
        /// <summary>只延迟合成选区，不执行浏览器脚本。</summary>
        public TaskCompletionSource<int[]> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => new((Task<T>)(object)Reply.Task);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}

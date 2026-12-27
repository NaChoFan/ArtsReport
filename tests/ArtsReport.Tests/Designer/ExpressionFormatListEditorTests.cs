using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>后续表达式格式编辑的真实回调、互斥副本、排序与单次撤销门禁。</summary>
public sealed class ExpressionFormatListEditorTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>添加General/移动/删除/清除保持原列表不变，完整列表提交，不共享可变策略。</summary>
    [Fact]
    public async Task OrderedOperationsSendIndependentWholeLists()
    {
        var original = Formats(); List<ReportExpressionFormat>? changed = null;
        var editor = Editor(original, value => changed = value);
        await Invoke(editor, "AddAsync"); Assert.Equal(3, changed!.Count); Assert.Null(changed[2].NumberFormat); Assert.Null(changed[2].ValueFormat); Assert.Equal(2, original.Count);
        Set(editor, changed); await Invoke(editor, "MoveAsync", 1, -1); Assert.NotNull(changed![0].NumberFormat); Assert.Equal("是", changed[1].ValueFormat!.TrueText);
        Set(editor, changed); await Invoke(editor, "RemoveAsync", 0); Assert.Equal(2, changed!.Count); Assert.Equal("是", changed[0].ValueFormat!.TrueText);
        changed[0].ValueFormat!.TrueText = "修改"; Assert.Equal("是", original[0].ValueFormat!.TrueText);
        Set(editor, changed); await Invoke(editor, "ClearAsync"); Assert.Empty(changed!); Assert.Equal(2, original.Count);
    }

    /// <summary>共享数值/值子编辑器互斥规则一致，清除不改另一策略；非法子配置不提交。</summary>
    [Fact]
    public async Task ChildPoliciesMutuallyReplaceWithoutChangingOtherPosition()
    {
        var original = Formats(); List<ReportExpressionFormat>? changed = null; int calls = 0;
        var editor = Editor(original, value => { changed = value; calls++; });
        await Invoke(editor, "SetNumberAsync", 0, new ReportNumberFormat { Percent = true, DecimalDigits = 3 });
        Assert.True(changed![0].NumberFormat!.Percent); Assert.Null(changed[0].ValueFormat); Assert.Equal("是", original[0].ValueFormat!.TrueText);
        Set(editor, changed); await Invoke(editor, "SetValueAsync", 0, new ReportValueFormat { Kind = ReportValueFormatKind.Boolean, TrueText = "=2+2", FalseText = " " });
        Assert.Null(changed![0].NumberFormat); Assert.Equal(" ", changed[0].ValueFormat!.FalseText); Assert.Equal(2, changed[1].NumberFormat!.DecimalDigits);
        Set(editor, changed); await Invoke(editor, "SetNumberAsync", 0, (object?)null); Assert.NotNull(changed![0].ValueFormat);
        int before = calls; Set(editor, changed); await Invoke(editor, "SetValueAsync", 0, new ReportValueFormat { Kind = ReportValueFormatKind.Boolean, TrueText = null! }); Assert.Equal(before, calls);
    }

    /// <summary>非法索引/步长不发送，非法导入可明确清除；null集合也不能默默新增默认列表。</summary>
    [Fact]
    public async Task InvalidAndRecoveryPathsAreExplicit()
    {
        int calls = 0; List<ReportExpressionFormat>? changed = null;
        var editor = Editor(Formats(), value => { calls++; changed = value; });
        await Invoke(editor, "MoveAsync", 0, -1); await Invoke(editor, "MoveAsync", 0, 2); await Invoke(editor, "RemoveAsync", -1); Assert.Equal(0, calls);
        Set(editor, [new() { NumberFormat = new(), ValueFormat = new() }]); await Invoke(editor, "AddAsync"); Assert.Equal(0, calls);
        await Invoke(editor, "ClearAsync"); Assert.Empty(changed!); Assert.Equal(1, calls);
        Set(editor, null); await Invoke(editor, "AddAsync"); Assert.Equal(1, calls); await Invoke(editor, "ClearAsync"); Assert.Equal(2, calls);
    }

    /// <summary>文本列表命令只改后续位置，正文/第一策略/Excel保真并一次撤销重做。</summary>
    [Fact]
    public async Task TextCommandKeepsFirstFormatAndUndoBoundary()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Text = "[A]|[B]"; text.ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "d" }; text.FormatString = "yyyy-mm-dd";
        var formats = Formats(); int before = Snapshots(state); state.SetTextAdditionalFormats(text, formats); Assert.Equal(before + 1, Snapshots(state));
        formats[0].ValueFormat!.TrueText = "外部修改"; Assert.Equal("是", text.AdditionalFormats[0].ValueFormat!.TrueText);
        Assert.Equal("[A]|[B]", text.Text); Assert.Equal("d", text.ValueFormat.Format); Assert.Equal("yyyy-mm-dd", text.FormatString);
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Empty(text.AdditionalFormats); Assert.Equal("d", text.ValueFormat!.Format);
        await state.RedoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal(2, text.AdditionalFormats.Count); Assert.Equal("是", text.AdditionalFormats[0].ValueFormat!.TrueText);
    }

    /// <summary>多选格各列表和策略副本独立，共用一快照，清除不改第一项、文本、跨度和Excel。</summary>
    [Fact]
    public async Task BatchCellsKeepIndependentCopiesAndSingleUndo()
    {
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1]; first.Text = "A"; second.Text = "B"; first.NumberFormat = new() { DecimalDigits = 1 }; first.FormatString = "0.000";
        state.SelectTableCell(table, first); state.SelectTableCell(table, second, true); int before = Snapshots(state); state.SetSelectedTableCellAdditionalFormats(Formats()); Assert.Equal(before + 1, Snapshots(state));
        Assert.NotSame(first.AdditionalFormats, second.AdditionalFormats); Assert.NotSame(first.AdditionalFormats[0].ValueFormat, second.AdditionalFormats[0].ValueFormat);
        first.AdditionalFormats[0].ValueFormat!.TrueText = "修改"; Assert.Equal("是", second.AdditionalFormats[0].ValueFormat!.TrueText);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Empty(table.Rows[0].Cells[0].AdditionalFormats); Assert.Empty(table.Rows[0].Cells[1].AdditionalFormats);
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Equal("是", table.Rows[0].Cells[1].AdditionalFormats[0].ValueFormat!.TrueText);
        state.SelectTableCell(table, table.Rows[0].Cells[0]); state.SelectTableCell(table, table.Rows[0].Cells[1], true); state.SetSelectedTableCellAdditionalFormats([]);
        Assert.Equal("A", table.Rows[0].Cells[0].Text); Assert.Equal("B", table.Rows[0].Cells[1].Text); Assert.Equal("0.000", table.Rows[0].Cells[0].FormatString); Assert.Equal(1, table.Rows[0].Cells[0].NumberFormat!.DecimalDigits);
    }

    /// <summary>非法完整列表在命令快照前拒绝，两个入口都不改变配置或撤销栈。</summary>
    [Fact]
    public void InvalidCommandCannotCaptureSnapshotOrMutate()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent); int before = Snapshots(state);
        Assert.Throws<ArgumentException>(() => state.SetTextAdditionalFormats(text, [new() { NumberFormat = new(), ValueFormat = new() }])); Assert.Empty(text.AdditionalFormats); Assert.Equal(before, Snapshots(state));
        state.AddTable(); before = Snapshots(state); Assert.Throws<ArgumentException>(() => state.SetSelectedTableCellAdditionalFormats(null!)); Assert.Equal(before, Snapshots(state));
    }

    /// <summary>真实布尔子编辑回调经列表编辑器进入文本事务，空白保真，不直接修改导入策略。</summary>
    [Fact]
    public async Task BooleanChildCallbackUsesRealListAndTextTransaction()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent); text.AdditionalFormats = Formats();
        var editor = Editor(text.AdditionalFormats, value => state.SetTextAdditionalFormats(text, value));
        var child = new ReportValueFormatEditor(); typeof(ReportValueFormatEditor).GetProperty("Value")!.SetValue(child, text.AdditionalFormats[0].ValueFormat);
        typeof(ReportValueFormatEditor).GetProperty("ValueChanged")!.SetValue(child, EventCallback.Factory.Create<ReportValueFormat?>(new object(), (ReportValueFormat? value) => Invoke(editor, "SetValueAsync", 0, value)));
        int before = Snapshots(state); await (Task)typeof(ReportValueFormatEditor).GetMethod("ChangeBooleanTextAsync", Private)!.Invoke(child, [false, new ChangeEventArgs { Value = " " }])!;
        Assert.Equal(" ", text.AdditionalFormats[0].ValueFormat!.FalseText); Assert.Equal(before + 1, Snapshots(state));
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal("否", text.AdditionalFormats[0].ValueFormat!.FalseText);
    }

    private static List<ReportExpressionFormat> Formats() => [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是", FalseText = "否" } }, new() { NumberFormat = new() { DecimalDigits = 2 } }];
    private static ExpressionFormatListEditor Editor(List<ReportExpressionFormat> value, Action<List<ReportExpressionFormat>> callback)
    {
        var editor = new ExpressionFormatListEditor(); Set(editor, value);
        typeof(ExpressionFormatListEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create<List<ReportExpressionFormat>>(new object(), callback)); return editor;
    }
    private static void Set(ExpressionFormatListEditor editor, List<ReportExpressionFormat>? value) => typeof(ExpressionFormatListEditor).GetProperty("Value")!.SetValue(editor, value);
    private static Task Invoke(ExpressionFormatListEditor editor, string method, params object?[] args) => (Task)typeof(ExpressionFormatListEditor).GetMethod(method, Private)!.Invoke(editor, args)!;
    private static int Snapshots(DesignerState state)
    {
        var stack = typeof(DesignerState).GetField("_undoSnapshots", Private)!.GetValue(state)!; return (int)stack.GetType().GetProperty("Count")!.GetValue(stack)!;
    }
}

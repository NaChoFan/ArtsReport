using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>原生值显示编辑器真实回调、空白、互斥和批量撤销回归。</summary>
public sealed class ValueFormatEditorTests
{
    /// <summary>真实类型切换产生独立默认配置，不直接修改父对象。</summary>
    [Theory]
    [InlineData("Date", "d")] [InlineData("Time", "t")] [InlineData("Custom", "G")] [InlineData("Boolean", "G")]
    public async Task KindUsesNativeDefaultAndIndependentCopy(string kind, string expected)
    {
        ReportValueFormat original = new() { Format = "literal" }; ReportValueFormat? changed = null;
        var editor = Editor(original, value => changed = value);
        await Invoke(editor, "ChangeKindAsync", kind);
        Assert.Equal(expected, changed!.Format); Assert.Equal(kind, changed.Kind.ToString());
        Assert.Equal("literal", original.Format); Assert.NotSame(original, changed);
        Assert.Equal("True", changed.TrueText); Assert.Equal("False", changed.FalseText);
    }

    /// <summary>格式内容不Trim；空串、空格及引用文字保持，不靠猜运行值来误拒绝合法草稿。</summary>
    [Theory]
    [InlineData("")] [InlineData(" ")] [InlineData("' date 'yyyy-MM-dd ")]
    public async Task FormatPreservesWhitespace(string format)
    {
        ReportValueFormat original = new() { Kind = ReportValueFormatKind.Date, Format = "d" }; ReportValueFormat? changed = null;
        var editor = Editor(original, value => changed = value);
        await Invoke(editor, "ChangeFormatAsync", format);
        Assert.Equal(format, changed!.Format); Assert.Equal("d", original.Format); Assert.Equal(ReportValueFormatKind.Date, changed.Kind);
    }

    /// <summary>清除回调明确发送null，未知类型不提交。</summary>
    [Fact]
    public async Task ClearAndInvalidKindHaveExplicitBoundaries()
    {
        int calls = 0; ReportValueFormat? changed = new();
        var editor = Editor(new(), value => { calls++; changed = value; });
        await Invoke(editor, "ChangeKindAsync", "Future"); Assert.Equal(0, calls);
        await Invoke(editor, "ChangeKindAsync", "None"); Assert.Equal(1, calls); Assert.Null(changed);
    }

    /// <summary>批量日期配置各格副本独立，清除保留正文/Excel，切换与撤销同一快照。</summary>
    [Fact]
    public async Task BatchValueFormatAndUndoAreIndependent()
    {
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1];
        first.Text = "A"; second.Text = "B"; first.FormatString = "yyyy-mm-dd"; first.NumberFormat = new() { DecimalDigits = 3 };
        state.SelectTableCell(table, first); state.SelectTableCell(table, second, true);
        ReportValueFormat format = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" };
        state.SetSelectedTableCellValueFormat(format);
        Assert.NotSame(format, first.ValueFormat); Assert.NotSame(first.ValueFormat, second.ValueFormat); Assert.Null(first.NumberFormat);
        format.Format = "changed"; Assert.Equal("yyyy-MM-dd", first.ValueFormat!.Format);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Null(table.Rows[0].Cells[0].ValueFormat); Assert.Equal(3, table.Rows[0].Cells[0].NumberFormat!.DecimalDigits);
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]); state.SelectTableCell(table, table.Rows[0].Cells[1], true);
        state.SetSelectedTableCellValueFormat(null);
        Assert.Null(table.Rows[0].Cells[0].ValueFormat); Assert.Null(table.Rows[0].Cells[1].ValueFormat);
        Assert.Equal("A", table.Rows[0].Cells[0].Text); Assert.Equal("B", table.Rows[0].Cells[1].Text); Assert.Equal("yyyy-mm-dd", table.Rows[0].Cells[0].FormatString);
    }

    /// <summary>非法配置在快照前拒绝，不产生无意义撤销或替换现有数字策略。</summary>
    [Fact]
    public void InvalidCommandDoesNotMutateModel()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.NumberFormat = new() { DecimalDigits = 2 };
        Assert.Throws<ArgumentException>(() => state.SetTextValueFormat(text, new() { Kind = (ReportValueFormatKind)999 }));
        Assert.Null(text.ValueFormat); Assert.Equal(2, text.NumberFormat.DecimalDigits);
    }

    /// <summary>Matrix值格式沿真实子编辑回调进入属性事务，保留正文/跨度/样式/Excel并撤销恢复原数字配置。</summary>
    [Fact]
    public async Task MatrixValueFormatUsesRealParentTransaction()
    {
        DesignerState state = new(); state.AddMatrix(); var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        TableCell original = new() { Text = "prototype", ColumnSpan = 2, FormatString = "0.0000", Background = "#112233", NumberFormat = new() { DecimalDigits = 3 } };
        matrix.Appearance = new() { Detail = new() { Height = 9, Detail = original } };
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var inspector = new PropertyInspector(); typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        var transaction = typeof(PropertyInspector).GetMethod("UpdateValue", flags)!;
        var parent = new MatrixCellAppearanceEditor();
        typeof(MatrixCellAppearanceEditor).GetProperty("Cell")!.SetValue(parent, original);
        typeof(MatrixCellAppearanceEditor).GetProperty("CellChanged")!.SetValue(parent, EventCallback.Factory.Create<TableCell>(new object(), (TableCell cell) =>
            transaction.Invoke(inspector, [(Action)(() => matrix.Appearance!.Detail.Detail = cell)])));
        var commit = typeof(MatrixCellAppearanceEditor).GetMethod("CommitValueFormatAsync", flags)!;
        var editor = Editor(new(), _ => { });
        typeof(ReportValueFormatEditor).GetProperty("ValueChanged")!.SetValue(editor,
            EventCallback.Factory.Create<ReportValueFormat?>(new object(), (ReportValueFormat? value) => (Task)commit.Invoke(parent, [value])!));
        await Invoke(editor, "ChangeKindAsync", "Custom");
        var changed = matrix.Appearance.Detail.Detail;
        Assert.Equal("G", changed.ValueFormat!.Format); Assert.Null(changed.NumberFormat); Assert.Equal(3, original.NumberFormat!.DecimalDigits);
        Assert.Equal("prototype", changed.Text); Assert.Equal(2, changed.ColumnSpan); Assert.Equal("0.0000", changed.FormatString); Assert.Equal("#112233", changed.Background);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Null(matrix.Appearance!.Detail.Detail.ValueFormat); Assert.Equal(3, matrix.Appearance.Detail.Detail.NumberFormat!.DecimalDigits); Assert.Equal(9, matrix.Appearance.Detail.Height);
    }

    private static ReportValueFormatEditor Editor(ReportValueFormat value, Action<ReportValueFormat?> callback)
    {
        var editor = new ReportValueFormatEditor();
        typeof(ReportValueFormatEditor).GetProperty("Value")!.SetValue(editor, value);
        typeof(ReportValueFormatEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create(new object(), callback));
        return editor;
    }
    private static Task Invoke(ReportValueFormatEditor editor, string method, string value)
        => (Task)typeof(ReportValueFormatEditor).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, [new ChangeEventArgs { Value = value }])!;
}

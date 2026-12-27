using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>生产外观编辑器合法副本、非法输入和统一撤销事务的行为回归。</summary>
public sealed class MatrixAppearanceEditorTests
{
    /// <summary>非法样式不提交、不污染父模型，错误包含中文说明。</summary>
    [Theory]
    [InlineData(nameof(TableCell.FontSize), "0")]
    [InlineData(nameof(TableCell.FontSize), "NaN")]
    [InlineData(nameof(TableCell.FontSize), "-1")]
    [InlineData(nameof(TableCell.BorderWidth), "Infinity")]
    [InlineData(nameof(TableCell.BorderWidth), "-1")]
    [InlineData(nameof(TableCell.Foreground), "url(bad)")]
    [InlineData(nameof(TableCell.Background), "#12345g")]
    [InlineData(nameof(TableCell.Bold), "bad")]
    [InlineData(nameof(TableCell.HorizontalAlignment), "99")]
    [InlineData(nameof(TableCell.VerticalAlignment), "99")]
    [InlineData(nameof(TableCell.BorderLines), "128")]
    public async Task InvalidCellStyleDoesNotCommit(string field, string input)
    {
        TableCell original = new() { FontSize = 12, Background = "#123456" };
        MatrixCellAppearanceEditor editor = new(); List<TableCell> changes = [];
        Set(editor, "Cell", original);
        Set(editor, "CellChanged", EventCallback.Factory.Create<TableCell>(new object(), (TableCell cell) => changes.Add(cell)));
        await CommitCell(editor, field, input);
        Assert.Empty(changes); Assert.Equal(12, original.FontSize); Assert.Equal("#123456", original.Background);
        Assert.IsType<string>(typeof(MatrixCellAppearanceEditor).GetField("_error", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor));
    }

    /// <summary>合法副本保留正文/表达式/原型跨度，false和null继承有独立含义，提交后清除旧错误。</summary>
    [Fact]
    public async Task CellStyleCommitsCopiesWithFalseAndInheritance()
    {
        TableCell original = new() { Text = "prototype", Expression = "ignored", ColumnSpan = 2, RowSpan = 3, Bold = true, FontSize = 12, NumberFormat = new() { DecimalDigits = 2 } };
        MatrixCellAppearanceEditor editor = new(); List<TableCell> changes = [];
        Set(editor, "Cell", original);
        Set(editor, "CellChanged", EventCallback.Factory.Create<TableCell>(new object(), (TableCell cell) => changes.Add(cell)));
        await CommitCell(editor, nameof(TableCell.FontSize), "bad");
        await CommitCell(editor, nameof(TableCell.Bold), "False");
        var copy = Assert.Single(changes);
        Assert.NotSame(original, copy); Assert.False(copy.Bold); Assert.True(original.Bold);
        Assert.Equal("prototype", copy.Text); Assert.Equal("ignored", copy.Expression);
        Assert.Equal(2, copy.ColumnSpan); Assert.Equal(3, copy.RowSpan);
        Assert.NotSame(original.NumberFormat, copy.NumberFormat);
        copy.NumberFormat!.DecimalDigits = 3; Assert.Equal(2, original.NumberFormat!.DecimalDigits);
        Assert.Null(typeof(MatrixCellAppearanceEditor).GetField("_error", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor));
        await CommitCell(editor, nameof(TableCell.FontSize), ""); Assert.Null(changes[^1].FontSize);
        await CommitCell(editor, nameof(TableCell.BorderWidth), "0"); Assert.Equal(0, changes[^1].BorderWidth);
        await CommitCell(editor, nameof(TableCell.Background), "#aabbcc"); Assert.Equal("#aabbcc", changes[^1].Background);
        await CommitCell(editor, nameof(TableCell.BorderLines), "Left, Bottom"); Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, changes[^1].BorderLines);
    }

    /// <summary>行高回调交给真实PropertyInspector事务；非法值无提交，合法编辑可撤销/重做。</summary>
    [Fact]
    public async Task RowHeightUsesInspectorTransactionAndUndoRedo()
    {
        DesignerState state = new(); state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        matrix.Appearance = new() { Detail = new() { Height = 6 } };
        PropertyInspector inspector = new();
        BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        var update = typeof(PropertyInspector).GetMethod("UpdateValue", flags)!;
        MatrixRowAppearanceEditor editor = new(); int commits = 0;
        Set(editor, "Row", matrix.Appearance.Detail);
        Set(editor, "EditRequested", EventCallback.Factory.Create<Action>(new object(), (Action action) => { commits++; update.Invoke(inspector, [action]); }));
        var commit = typeof(MatrixRowAppearanceEditor).GetMethod("CommitHeightAsync", flags)!;
        foreach (string bad in new[] { "NaN", "Infinity", "-1", "" })
            await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = bad }])!;
        Assert.Equal(0, commits); Assert.Equal(6, matrix.Appearance.Detail.Height);
        await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = "9.5" }])!;
        Assert.Equal(1, commits); Assert.Equal(9.5, matrix.Appearance.Detail.Height);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent); Assert.Equal(6, matrix.Appearance!.Detail.Height);
        await state.RedoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent); Assert.Equal(9.5, matrix.Appearance!.Detail.Height);
        var current = matrix;
        MatrixCellAppearanceEditor cellEditor = new();
        Set(cellEditor, "Cell", matrix.Appearance.Detail.Detail);
        Set(cellEditor, "CellChanged", EventCallback.Factory.Create<TableCell>(new object(),
            (TableCell cell) => update.Invoke(inspector, [(Action)(() => current.Appearance!.Detail.Detail = cell)])));
        await CommitCell(cellEditor, nameof(TableCell.Background), "#aabbcc");
        Assert.Equal("#aabbcc", current.Appearance.Detail.Detail.Background);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Null(matrix.Appearance!.Detail.Detail.Background); Assert.Equal(9.5, matrix.Appearance.Detail.Height);
        await state.RedoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal("#aabbcc", matrix.Appearance!.Detail.Detail.Background);
        current = matrix;
        current.ColumnSizes = new() { RowHeaders = [new() { Width = 17 }] };
        update.Invoke(inspector, [(Action)(() => current.Appearance = null)]);
        Assert.Null(current.Appearance); Assert.Equal(17, current.ColumnSizes.RowHeaders[0].Width);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal("#aabbcc", matrix.Appearance!.Detail.Detail.Background);
        Assert.Equal(9.5, matrix.Appearance.Detail.Height); Assert.Equal(17, matrix.ColumnSizes!.RowHeaders[0].Width);
    }

    /// <summary>回调与参数经反射设置，避免绕过Blazor参数规范产生BL0005。</summary>
    private static void Set(object editor, string name, object value) => editor.GetType().GetProperty(name)!.SetValue(editor, value);
    /// <summary>调用生产样式提交逻辑，不另造测试专用编辑器。</summary>
    private static Task CommitCell(MatrixCellAppearanceEditor editor, string field, string input) =>
        (Task)typeof(MatrixCellAppearanceEditor).GetMethod("CommitAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, [new ChangeEventArgs { Value = input }, field])!;
}

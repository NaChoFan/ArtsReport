using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>原生数值显示编辑的范围、副本、模式切换与批量单格撤销边界。</summary>
public sealed class NumberFormatEditorTests
{
    /// <summary>非法输入不提交副本或改变父模型，整数不能接受小数或非有限值。</summary>
    [Theory]
    [InlineData(nameof(ReportNumberFormat.DecimalDigits), "-1")]
    [InlineData(nameof(ReportNumberFormat.DecimalDigits), "100")]
    [InlineData(nameof(ReportNumberFormat.DecimalDigits), "1.5")]
    [InlineData(nameof(ReportNumberFormat.DecimalDigits), "NaN")]
    [InlineData(nameof(ReportNumberFormat.PositivePattern), "4")]
    [InlineData(nameof(ReportNumberFormat.NegativePattern), "16")]
    [InlineData(nameof(ReportNumberFormat.DecimalSeparator), "")]
    [InlineData(nameof(ReportNumberFormat.UseLocale), "bad")]
    [InlineData("Kind", "bad")]
    public async Task InvalidInputsDoNotCommit(string field, string value)
    {
        ReportNumberFormat original = new() { Currency = true, UseLocale = false, DecimalDigits = 2 };
        List<ReportNumberFormat?> changes = [];
        var editor = Editor(original, format => changes.Add(format));
        await Commit(editor, field, value);
        Assert.Empty(changes); Assert.Equal(2, original.DecimalDigits); Assert.Equal(".", original.DecimalSeparator);
        Assert.IsType<string>(typeof(ReportNumberFormatEditor).GetField("_error", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor));
    }

    /// <summary>分隔符空白/货币符号空串、零与空小数位有独立含义；切换类型修正超范围负模式只作用副本。</summary>
    [Fact]
    public async Task ValidInputCopiesPreserveWhitespaceAndNullableDigits()
    {
        ReportNumberFormat original = new() { Currency = true, UseLocale = false, DecimalDigits = 2, NegativePattern = 15 };
        List<ReportNumberFormat?> changes = [];
        var editor = Editor(original, format => changes.Add(format));
        await Commit(editor, nameof(ReportNumberFormat.GroupSeparator), " ");
        var copy = Assert.Single(changes); Assert.NotSame(original, copy); Assert.Equal(" ", copy!.GroupSeparator); Assert.Equal(",", original.GroupSeparator);
        await Commit(editor, nameof(ReportNumberFormat.DecimalDigits), "0"); Assert.Equal(0, changes[^1]!.DecimalDigits);
        await Commit(editor, nameof(ReportNumberFormat.DecimalDigits), ""); Assert.Null(changes[^1]!.DecimalDigits);
        await Commit(editor, nameof(ReportNumberFormat.CurrencySymbol), ""); Assert.Equal("", changes[^1]!.CurrencySymbol);
        await Commit(editor, "Kind", "Number"); Assert.False(changes[^1]!.Currency); Assert.Equal(1, changes[^1]!.NegativePattern); Assert.Equal(15, original.NegativePattern);
        await Commit(editor, "Kind", "None"); Assert.Null(changes[^1]);
    }

    /// <summary>区域模式只校验参与项，导入的隐藏无效参数可用重置修复，再关闭区域模式。</summary>
    [Fact]
    public async Task ResetRepairsHiddenImportedSettings()
    {
        ReportNumberFormat original = new() { Currency = true, UseLocale = true, NegativePattern = 99 };
        List<ReportNumberFormat?> changes = [];
        var editor = Editor(original, format => changes.Add(format));
        await Commit(editor, nameof(ReportNumberFormat.UseLocale), "False"); Assert.Empty(changes);
        await (Task)typeof(ReportNumberFormatEditor).GetMethod("ResetAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
        var reset = Assert.Single(changes)!; Assert.True(reset.Currency); Assert.True(reset.UseLocale); Assert.Equal(0, reset.NegativePattern);
        typeof(ReportNumberFormatEditor).GetProperty("Value")!.SetValue(editor, reset);
        await Commit(editor, nameof(ReportNumberFormat.UseLocale), "False"); Assert.False(changes[^1]!.UseLocale); Assert.Equal(99, original.NegativePattern);
    }

    /// <summary>普通表格多格原生格式一次事务写入独立副本，撤销/重做与恢复不改正文或Excel格式。</summary>
    [Fact]
    public async Task TableRangeUsesOneUndoAndIndependentFormats()
    {
        DesignerState state = new(); state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1];
        first.Text = "A"; second.Text = "B"; first.FormatString = "#,##0.00"; second.FormatString = "0.0";
        state.SelectTableCell(table, first); state.SelectTableCell(table, second, true); Assert.Equal(2, state.SelectedTableCells.Count);
        ReportNumberFormat source = new() { Currency = true, DecimalDigits = 3 };
        state.SetSelectedTableCellNumberFormat(source);
        Assert.Equal(3, first.NumberFormat!.DecimalDigits); Assert.Equal(3, second.NumberFormat!.DecimalDigits);
        Assert.NotSame(source, first.NumberFormat); Assert.NotSame(first.NumberFormat, second.NumberFormat);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Null(table.Rows[0].Cells[0].NumberFormat); Assert.Null(table.Rows[0].Cells[1].NumberFormat);
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(3, table.Rows[0].Cells[0].NumberFormat!.DecimalDigits); Assert.Equal(3, table.Rows[0].Cells[1].NumberFormat!.DecimalDigits);
        Assert.Throws<ArgumentException>(() => state.SetSelectedTableCellNumberFormat(new() { DecimalDigits = -1 }));
        state.SelectTableCell(table, table.Rows[0].Cells[0]); state.SelectTableCell(table, table.Rows[0].Cells[1], true);
        state.SetSelectedTableCellNumberFormat(null);
        Assert.All(table.Rows[0].Cells.Take(2), cell => Assert.Null(cell.NumberFormat));
        Assert.Equal("A", table.Rows[0].Cells[0].Text); Assert.Equal("B", table.Rows[0].Cells[1].Text);
        Assert.Equal("#,##0.00", table.Rows[0].Cells[0].FormatString); Assert.Equal("0.0", table.Rows[0].Cells[1].FormatString);
    }

    /// <summary>交叉表格式沿生产两级组件回调进入真实属性事务，撤销保留行高、正文与独立Excel格式。</summary>
    [Fact]
    public async Task MatrixFormatUsesInspectorTransactionWithoutLosingStyle()
    {
        DesignerState state = new(); state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        TableCell original = new() { Text = "prototype", Expression = "ignored", Background = "#aabbcc", FontSize = 14,
            ColumnSpan = 2, FormatString = "#,##0.00", NumberFormat = new() { Currency = true, UseLocale = false, DecimalDigits = 2 } };
        matrix.Appearance = new() { Detail = new() { Height = 9, Detail = original } };
        BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        PropertyInspector inspector = new(); typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        var transaction = typeof(PropertyInspector).GetMethod("UpdateValue", flags)!;
        MatrixCellAppearanceEditor cellEditor = new();
        typeof(MatrixCellAppearanceEditor).GetProperty("Cell")!.SetValue(cellEditor, original);
        typeof(MatrixCellAppearanceEditor).GetProperty("CellChanged")!.SetValue(cellEditor,
            EventCallback.Factory.Create<TableCell>(new object(), (TableCell cell) => transaction.Invoke(inspector, [(Action)(() => matrix.Appearance!.Detail.Detail = cell)])));
        var parentCommit = typeof(MatrixCellAppearanceEditor).GetMethod("CommitNumberFormatAsync", flags)!;
        ReportNumberFormatEditor editor = new();
        typeof(ReportNumberFormatEditor).GetProperty("Value")!.SetValue(editor, original.NumberFormat);
        typeof(ReportNumberFormatEditor).GetProperty("ValueChanged")!.SetValue(editor,
            EventCallback.Factory.Create<ReportNumberFormat?>(new object(), (ReportNumberFormat? value) => (Task)parentCommit.Invoke(cellEditor, [value])!));
        await Commit(editor, nameof(ReportNumberFormat.DecimalDigits), "3");
        var changed = matrix.Appearance.Detail.Detail;
        Assert.Equal(3, changed.NumberFormat!.DecimalDigits); Assert.Equal(2, original.NumberFormat!.DecimalDigits);
        Assert.Equal("#,##0.00", changed.FormatString); Assert.Equal("#aabbcc", changed.Background); Assert.Equal(14, changed.FontSize);
        Assert.Equal("prototype", changed.Text); Assert.Equal("ignored", changed.Expression); Assert.Equal(2, changed.ColumnSpan);
        await state.UndoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(2, matrix.Appearance!.Detail.Detail.NumberFormat!.DecimalDigits); Assert.Equal(9, matrix.Appearance.Detail.Height);
        await state.RedoAsync(); matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal(3, matrix.Appearance!.Detail.Detail.NumberFormat!.DecimalDigits); Assert.Equal("#,##0.00", matrix.Appearance.Detail.Detail.FormatString);
    }

    /// <summary>通过Blazor参数反射设置生产编辑器，不绕过参数规范暴露BL0005。</summary>
    private static ReportNumberFormatEditor Editor(ReportNumberFormat value, Action<ReportNumberFormat?> callback)
    {
        ReportNumberFormatEditor editor = new();
        typeof(ReportNumberFormatEditor).GetProperty("Value")!.SetValue(editor, value);
        typeof(ReportNumberFormatEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create(new object(), callback));
        return editor;
    }
    /// <summary>调用真实生产提交逻辑，不在测试中复制校验或修改规则。</summary>
    private static Task Commit(ReportNumberFormatEditor editor, string field, string value) => (Task)typeof(ReportNumberFormatEditor)
        .GetMethod("CommitAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, [new ChangeEventArgs { Value = value }, field])!;
}

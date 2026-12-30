using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer;

/// <summary>从设计器空白草稿验证二维码、复选框和格内对象，不需要业务模板或外部数据。</summary>
public sealed class DesignerQrAndCellObjectTests
{
    /// <summary>静态二维码按实际模块数测量，静区开关仅影响外框。动态表达式不在设计时执行。</summary>
    [Fact]
    public void QrSizingUsesActualMatrixAndKeepsTheFixedRectangle()
    {
        DesignerState state = new();
        state.AddBarcode();
        var code = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        code.Kind = BarcodeKind.QrCode;
        code.Value = "ABC";
        var rectangle = (code.Width, code.Height);
        Assert.Null(state.GetQrPreviewSide(code));
        Assert.True(state.UpdateQrSizing(code, .5, true));
        Assert.Equal(21, state.GetStaticQrPreview(code)!.MatrixSize);
        Assert.Equal(29 * 2 * 25.4 / 96, state.GetQrPreviewSide(code)!.Value, 6);
        Assert.True(state.UpdateQrSizing(code, .5, false));
        Assert.Equal(21 * 2 * 25.4 / 96, state.GetQrPreviewSide(code)!.Value, 6);
        Assert.False(state.UpdateQrSizing(code, double.NaN, true));
        Assert.False(state.UpdateQrSizing(code, 0, true));
        Assert.False(code.QrQuietZone);
        code.Value = new string('A', 80);
        Assert.True(state.GetStaticQrPreview(code)!.MatrixSize > 21);
        code.Expression = "[Fields.Code]";
        Assert.Null(state.GetStaticQrPreview(code));
        Assert.Null(state.GetQrPreviewSide(code));
        Assert.True(state.UpdateQrSizing(code, null, true));
        Assert.Equal(rectangle, (code.Width, code.Height));
    }

    /// <summary>合并格按跨度约束毫米坐标。格式、删除与撤销命令只针对子项，旧对象回调无法修改新文档。</summary>
    [Fact]
    public async Task ChildSelectionSurvivesUndoAndDoesNotModifyParent()
    {
        DesignerState state = new();
        state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var cell = table.Rows[0].Cells[0];
        state.SelectTableCell(table, cell);
        state.SelectTableCell(table, table.Rows[0].Cells[1], true);
        state.InsertCellObject(table, cell, DesignerToolKind.Text);
        Assert.Empty(cell.Components);
        Assert.True(state.MergeSelectedTableCells());
        state.InsertCellObject(table, cell, DesignerToolKind.Barcode);
        var barcode = Assert.IsType<BarcodeObject>(state.SelectedCellObject);
        Assert.Same(barcode, Assert.Single(cell.Components));
        state.RemoveCellObject(barcode);
        Assert.Empty(cell.Components);
        state.InsertCellObject(table, cell, DesignerToolKind.Text);
        var child = Assert.IsType<TextObject>(state.SelectedCellObject);
        string parentText = cell.Text;
        Assert.Null(state.UpdateSelectedMeasurement(nameof(ReportComponent.Left), 46));
        Assert.NotNull(state.UpdateSelectedMeasurement(nameof(ReportComponent.Width), 40));
        Assert.Equal(46, child.Left);
        state.SetSelectedFontSize(15);
        state.SetSelectedTextHorizontalAlignment(TextHorizontalAlignment.Center);
        Assert.Equal(15d, child.FontSize);
        Assert.Equal(TextHorizontalAlignment.Center, child.HorizontalAlignment);
        Assert.Null(cell.FontSize);
        state.DeleteSelection();
        Assert.Empty(cell.Components);
        Assert.Equal(parentText, cell.Text);
        await state.UndoAsync();
        var restored = Assert.IsType<TextObject>(state.SelectedCellObject);
        Assert.NotSame(child, restored);
        state.EditCellObject(child, () => restored.Text = "错误回调");
        Assert.NotEqual("错误回调", restored.Text);
        Assert.Same(restored, Assert.Single(state.SelectedTableCell!.Components));
        await state.RedoAsync();
        Assert.Null(state.SelectedCellObject);
        Assert.Empty(state.SelectedTableCell!.Components);
        Assert.Equal(parentText, state.SelectedTableCell.Text);
    }

    /// <summary>普通复选框和格内复选框状态分别保存；格内文本、对象顺序、相对坐标与二维码偏好均可重开。</summary>
    /// <param name="file">只用于选择模板格式，不写入文件系统。</param>
    [Theory]
    [InlineData("form.frx")]
    [InlineData("form.artsreport.json")]
    [InlineData("form.artsreport.xml")]
    public async Task NewObjectsRoundTripViaDesigner(string file)
    {
        DesignerState state = new();
        state.NewReport();
        state.AddBarcode();
        var code = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        code.Kind = BarcodeKind.QrCode;
        Assert.True(state.UpdateQrSizing(code, .55, false));
        state.AddCheckBox();
        var outer = Assert.IsType<CheckBoxObject>(state.SelectedComponent);
        outer.IsChecked = false;
        outer.UncheckedSymbol = CheckBoxUncheckedSymbol.Minus;
        state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        var cell = table.Rows[0].Cells[0];
        state.SelectTableCell(table, cell);
        state.InsertCellObject(table, cell, DesignerToolKind.CheckBox);
        var check = Assert.IsType<CheckBoxObject>(state.SelectedCellObject);
        state.EditCellObject(check, () => check.CheckedSymbol = CheckBoxCheckedSymbol.Plus);
        state.InsertCellObject(table, cell, DesignerToolKind.Text);
        var text = Assert.IsType<TextObject>(state.SelectedCellObject);
        state.EditCellObject(text, () => text.Text = "格内说明");
        Assert.True(text.Left > check.Left);
        state.SelectCellObject(table, cell, check);
        Assert.Same(check, state.SelectedCellObject);
        string template = await state.SaveTemplateAsync(file);
        Assert.Null(state.ErrorMessage);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(template, file);
        Assert.Null(reopened.ErrorMessage);
        var components = reopened.Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToList();
        var qr = Assert.Single(components.OfType<BarcodeObject>());
        Assert.Equal(.55, qr.QrAutoZoom);
        Assert.False(qr.QrQuietZone);
        var ordinary = Assert.Single(components.OfType<CheckBoxObject>());
        Assert.False(ordinary.IsChecked);
        Assert.Equal(CheckBoxUncheckedSymbol.Minus, ordinary.UncheckedSymbol);
        var result = Assert.Single(components.OfType<TableObject>()).Rows[0].Cells[0];
        Assert.Equal(cell.Text, result.Text);
        Assert.Equal(2, result.Components.Count);
        var embedded = Assert.IsType<CheckBoxObject>(result.Components[0]);
        Assert.True(embedded.IsChecked);
        Assert.Equal(CheckBoxCheckedSymbol.Plus, embedded.CheckedSymbol);
        var label = Assert.IsType<TextObject>(result.Components[1]);
        Assert.Equal(text.Text, label.Text);
        Assert.Equal(text.Left, label.Left, 3);
    }
}

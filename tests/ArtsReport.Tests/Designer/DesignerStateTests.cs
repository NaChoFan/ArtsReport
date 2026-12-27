using ArtsReport.Tests.Export.Excel;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Designer;

/// <summary>
/// 包含设计器状态测试。
/// </summary>
public sealed class DesignerStateTests
{
    /// <summary>
    /// 验证设计器参考线按页面隔离、规范化，并把一次移动合并为单个撤销步骤。
    /// </summary>
    [Fact]
    public void DesignerGuideStoreSupportsPerPageMoveRemoveAndUndo()
    {
        DesignerGuideStore store = new();
        DesignerPageGuides firstPage = store.GetOrCreate("page-1");
        DesignerPageGuides secondPage = store.GetOrCreate("page-2");

        int verticalIndex = firstPage.Add(DesignerGuideOrientation.Vertical, 20);
        firstPage.Add(DesignerGuideOrientation.Horizontal, 35);
        Assert.True(firstPage.Move(DesignerGuideOrientation.Vertical, verticalIndex, 42.5));
        Assert.Empty(secondPage.Vertical);
        Assert.Equal(42.5, firstPage.Vertical[0], precision: 6);

        Assert.True(firstPage.Undo());
        Assert.Equal(20, firstPage.Vertical[0], precision: 6);
        Assert.True(firstPage.Remove(DesignerGuideOrientation.Horizontal, 0));
        Assert.Empty(firstPage.Horizontal);
        Assert.True(firstPage.Undo());
        Assert.Equal(35, firstPage.Horizontal[0], precision: 6);

        firstPage.Vertical.AddRange([double.NaN, -1, 20.0004]);
        store.Normalize();
        Assert.Single(firstPage.Vertical);

        string workspaceJson = System.Text.Json.JsonSerializer.Serialize(store);
        DesignerGuideStore restored = System.Text.Json.JsonSerializer.Deserialize<DesignerGuideStore>(workspaceJson)!;
        restored.Normalize();
        Assert.Equal(20, restored.GetOrCreate("page-1").Vertical[0], precision: 6);
        Assert.Equal(35, restored.GetOrCreate("page-1").Horizontal[0], precision: 6);
        Assert.False(restored.GetOrCreate("page-1").CanUndo);
    }

    /// <summary>验证 WebAssembly 设计器真实注册 FRX 读写器，而不是把 .frx 误交给普通 XML 序列化器。</summary>
    [Fact]
    public async Task DesignerStateCanOpenAndSaveFrxTemplate()
    {
        const string frx = """
            <?xml version="1.0" encoding="utf-8"?>
            <Report ReportInfo.Name="网页 FRX">
              <ReportPage Name="Page1" PaperWidth="120" PaperHeight="80">
                <DataBand Name="Data1" Height="75.6">
                  <ContainerObject Name="Card" Left="18.9" Top="7.56" Width="113.4" Height="37.8">
                    <TextObject Name="Title" Left="7.56" Top="3.78" Width="75.6" Height="18.9" Text="可编辑" />
                  </ContainerObject>
                </DataBand>
              </ReportPage>
            </Report>
            """;
        DesignerState state = new();

        await state.OpenTemplateAsync(frx, "web-designer.frx");

        Assert.Null(state.ErrorMessage);
        Assert.Equal("网页 FRX", state.Report.Name);
        ContainerObject container = Assert.IsType<ContainerObject>(Assert.Single(state.Report.Pages[0].Bands[0].Components));
        Assert.Equal("Title", Assert.Single(container.Components).Name);

        string saved = await state.SaveTemplateAsync("web-designer.frx");
        Assert.Contains("<ContainerObject", saved, StringComparison.Ordinal);
        Assert.Contains("<TextObject", saved, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证设计器可以导出并重新打开 JSON 模板。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanSaveAndOpenJson()
    {
        DesignerState state = new();
        state.AddText();

        string json = await state.SaveJsonAsync();
        await state.OpenJsonAsync(json);

        Assert.False(state.HasUnsavedChanges);
        Assert.Null(state.ErrorMessage);
        Assert.Contains(state.SelectedBand!.Components, component => component.Name.StartsWith("Text", StringComparison.Ordinal));
    }

    /// <summary>
    /// 验证设计器可以按文件名导出并重新打开 XML 模板。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanSaveAndOpenXmlTemplate()
    {
        DesignerState state = new();
        state.AddText();

        string xml = await state.SaveTemplateAsync("report.artsreport.xml");

        Assert.Contains("<?xml", xml, StringComparison.Ordinal);
        Assert.True(state.HasUnsavedChanges);

        DesignerState loaded = new();
        await loaded.OpenTemplateAsync(xml, "report.artsreport.xml");

        Assert.Null(loaded.ErrorMessage);
        Assert.False(loaded.HasUnsavedChanges);
        Assert.Contains(loaded.SelectedBand!.Components, component => component.Name.StartsWith("Text", StringComparison.Ordinal));
    }

    /// <summary>
    /// 验证设计器打开无效 JSON 时返回中文错误。
    /// </summary>
    [Fact]
    public async Task DesignerStateReportsInvalidJson()
    {
        DesignerState state = new();

        await state.OpenJsonAsync("{ invalid json");

        Assert.NotNull(state.ErrorMessage);
        Assert.Contains("打开模板失败", state.ErrorMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证设计器可以基于当前报表生成 HTML 预览。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanPreviewHtml()
    {
        DesignerState state = new();
        state.AddText();

        string html = await state.PreviewHtmlAsync();

        Assert.Contains("<!doctype html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("文本", html, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证设计器可以基于当前报表生成 PDF 数据地址。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanExportPdfDataUrl()
    {
        DesignerState state = new();

        string dataUrl = await state.ExportPdfDataUrlAsync();

        Assert.StartsWith("data:application/pdf;base64,", dataUrl, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证设计器可以撤销和重做组件添加。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanUndoAndRedoComponentAdd()
    {
        DesignerState state = new();
        int initialCount = state.SelectedBand!.Components.Count;

        state.AddText();

        Assert.True(state.CanUndo);
        Assert.Equal(initialCount + 1, state.SelectedBand.Components.Count);

        await state.UndoAsync();

        Assert.True(state.CanRedo);
        Assert.Equal(initialCount, state.SelectedBand!.Components.Count);

        await state.RedoAsync();

        Assert.Equal(initialCount + 1, state.SelectedBand!.Components.Count);
    }

    /// <summary>
    /// 验证设计器页面设置可以保存并参与撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanEditAndUndoPageSettings()
    {
        DesignerState state = new();
        ReportPage page = state.SelectedPage!;

        state.SelectPage(page);
        state.CaptureEditSnapshot();
        page.Settings.Width = 148;
        page.Settings.Height = 210;
        page.Settings.Orientation = PageOrientation.Landscape;
        state.MarkChanged();

        Assert.Null(state.SelectedBand);
        Assert.True(state.HasUnsavedChanges);
        Assert.True(state.CanUndo);

        string json = await state.SaveJsonAsync();

        Assert.Contains("\"width\": 148", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"orientation\": \"Landscape\"", json, StringComparison.OrdinalIgnoreCase);

        await state.UndoAsync();

        Assert.Equal(210, state.SelectedPage!.Settings.Width);
        Assert.Equal(PageOrientation.Portrait, state.SelectedPage.Settings.Orientation);
    }

    /// <summary>
    /// 验证设计器表格单元格、行和列可以保存并参与撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanEditAndUndoTableCells()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell cell = table.Rows[0].Cells[0];

        state.UpdateTableCellText(cell, "商品名称");
        state.UpdateTableCellExpression(cell, "[Fields.Name]");
        state.AddTableColumn(table);
        state.AddTableRow(table);

        Assert.Equal("商品名称", table.Rows[0].Cells[0].Text);
        Assert.Equal("[Fields.Name]", table.Rows[0].Cells[0].Expression);
        Assert.True(table.Rows.All(row => row.Cells.Count == 4));
        Assert.Equal(3, table.Rows.Count);

        string json = await state.SaveJsonAsync();

        Assert.Contains("[Fields.Name]", json, StringComparison.Ordinal);

        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);
        TableObject loadedTable = Assert.IsType<TableObject>(loaded.SelectedBand!.Components.Single());
        Assert.Equal("商品名称", loadedTable.Rows[0].Cells[0].Text);
        Assert.Equal("[Fields.Name]", loadedTable.Rows[0].Cells[0].Expression);

        await state.UndoAsync();

        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal(2, table.Rows.Count);
        Assert.True(table.Rows.All(row => row.Cells.Count == 4));
    }

    /// <summary>
    /// 验证表格插入行会继承相邻单元格格式，并把当前格保持在原列。
    /// </summary>
    [Fact]
    public void DesignerStateCanInsertAndRemoveTableRowAroundSelectedCell()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell templateCell = table.Rows[1].Cells[1];
        templateCell.FormatString = "#,##0.00";
        templateCell.HorizontalAlignment = TextHorizontalAlignment.Right;
        templateCell.BorderColor = "#336699";
        state.SelectTableCell(table, templateCell);

        state.InsertTableRow(table, 1);

        TableRow insertedRow = table.Rows[1];
        TableCell insertedCell = insertedRow.Cells[1];
        Assert.Equal(3, table.Rows.Count);
        Assert.Same(insertedCell, state.SelectedTableCell);
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
        Assert.Equal("#,##0.00", insertedCell.FormatString);
        Assert.Equal(TextHorizontalAlignment.Right, insertedCell.HorizontalAlignment);
        Assert.Equal("#336699", insertedCell.BorderColor);
        Assert.Empty(insertedCell.Text);
        Assert.Null(insertedCell.Expression);

        state.RemoveTableRow(table, insertedRow);

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
    }

    /// <summary>
    /// 验证表格插入列会逐行继承相邻格式，并把当前格保持在原行。
    /// </summary>
    [Fact]
    public void DesignerStateCanInsertAndRemoveTableColumnAroundSelectedCell()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell templateCell = table.Rows[1].Cells[1];
        templateCell.VerticalAlignment = TextVerticalAlignment.Center;
        templateCell.BorderWidth = 1.5;
        state.SelectTableCell(table, templateCell);

        state.InsertTableColumn(table, 1);

        TableCell insertedCell = table.Rows[1].Cells[1];
        Assert.All(table.Rows, row => Assert.Equal(4, row.Cells.Count));
        Assert.Same(insertedCell, state.SelectedTableCell);
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
        Assert.Equal(TextVerticalAlignment.Center, insertedCell.VerticalAlignment);
        Assert.Equal(1.5, insertedCell.BorderWidth);
        Assert.Null(insertedCell.Expression);

        state.RemoveTableColumn(table, 1);

        Assert.All(table.Rows, row => Assert.Equal(3, row.Cells.Count));
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
    }

    /// <summary>
    /// 验证表格当前格支持方向键语义、Tab 循环和可撤销的内容清空。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanNavigateAndClearSelectedTableCell()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]);

        Assert.True(state.MoveTableCellSelection(0, 1));
        Assert.Equal(0, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
        Assert.True(state.MoveTableCellSelection(1, 0));
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(1, state.SelectedTableColumnIndex);
        Assert.True(state.SelectNextTableCell());
        Assert.Equal(2, state.SelectedTableColumnIndex);
        Assert.True(state.SelectNextTableCell());
        Assert.Equal(0, state.SelectedTableRowIndex);
        Assert.Equal(0, state.SelectedTableColumnIndex);
        Assert.True(state.SelectNextTableCell(reverse: true));
        Assert.Equal(1, state.SelectedTableRowIndex);
        Assert.Equal(2, state.SelectedTableColumnIndex);

        Assert.True(state.ClearSelectedTableCellContent());
        Assert.Null(table.Rows[1].Cells[2].Expression);
        Assert.Empty(table.Rows[1].Cells[2].Text);

        await state.UndoAsync();

        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal("[Data.Amount]", table.Rows[1].Cells[2].Expression);
    }

    /// <summary>撤销和重做清空内容时保留选区方向，重复清空空白区域不能删除表格或占用撤销记录。</summary>
    [Fact]
    public async Task ClearingTableRangePreservesAnchorThroughUndoAndRedo()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[1].Cells[1]);
        state.SelectTableCell(table, table.Rows[0].Cells[0], extendRange: true);
        Assert.True(state.ClearSelectedTableCellContent());
        Assert.False(state.ClearSelectedTableCellContent());

        await state.UndoAsync();
        Assert.Equal(4, state.SelectedTableCells.Count);
        Assert.Equal((0, 0), (state.SelectedTableRowIndex, state.SelectedTableColumnIndex));
        Assert.Contains(state.SelectedTableCells, cell => !string.IsNullOrEmpty(cell.Expression));

        await state.RedoAsync();
        Assert.Equal(4, state.SelectedTableCells.Count);
        Assert.All(state.SelectedTableCells, cell => Assert.True(cell.Text.Length == 0 && cell.Expression is null));
        Assert.True(state.MoveTableCellSelection(0, 1, extendRange: true));
        Assert.Equal(2, state.SelectedTableCells.Count);
    }

    /// <summary>
    /// 验证 Shift 选择使用逻辑网格形成矩形，并可把整个范围作为一次撤销操作合并。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanSelectAndMergeTableCellRectangle()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell keeper = table.Rows[0].Cells[0];
        state.SelectTableCell(table, keeper);
        state.SelectTableCell(table, table.Rows[1].Cells[1], extendRange: true);

        Assert.Equal(4, state.SelectedTableCells.Count);
        Assert.True(state.CanMergeSelectedTableCells);
        Assert.True(state.MergeSelectedTableCells());

        Assert.Same(keeper, state.SelectedTableCell);
        Assert.Equal(2, keeper.RowSpan);
        Assert.Equal(2, keeper.ColumnSpan);
        Assert.Equal(2, table.Rows[0].Cells.Count);
        Assert.Single(table.Rows[1].Cells);
        Assert.True(state.CanSplitSelectedTableCell);

        await state.UndoAsync();

        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.All(table.Rows, row => Assert.Equal(3, row.Cells.Count));
        Assert.All(table.Rows.SelectMany(row => row.Cells), cell =>
        {
            Assert.Equal(1, cell.RowSpan);
            Assert.Equal(1, cell.ColumnSpan);
        });
    }

    /// <summary>
    /// 验证拆分跨行跨列单元格会补齐逻辑矩形、继承格式并保留左上角正文。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanSplitMergedTableCellAndUndo()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell keeper = table.Rows[0].Cells[0];
        keeper.BorderColor = "#336699";
        string originalText = keeper.Text;
        state.SelectTableCell(table, keeper);
        state.SelectTableCell(table, table.Rows[1].Cells[1], extendRange: true);
        Assert.True(state.MergeSelectedTableCells());

        Assert.True(state.SplitSelectedTableCell());

        Assert.Equal(4, state.SelectedTableCells.Count);
        Assert.All(table.Rows, row => Assert.Equal(3, row.Cells.Count));
        Assert.Equal(originalText, table.Rows[0].Cells[0].Text);
        Assert.All(new[] { table.Rows[0].Cells[1], table.Rows[1].Cells[0], table.Rows[1].Cells[1] }, cell =>
        {
            Assert.Empty(cell.Text);
            Assert.Equal("#336699", cell.BorderColor);
            Assert.Equal(1, cell.RowSpan);
            Assert.Equal(1, cell.ColumnSpan);
        });

        await state.UndoAsync();

        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal(2, table.Rows[0].Cells[0].RowSpan);
        Assert.Equal(2, table.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(2, table.Rows[0].Cells.Count);
        Assert.Single(table.Rows[1].Cells);
    }

    /// <summary>
    /// 验证功能区格式命令会一次应用到整个逻辑矩形，并由布局层保留单元格覆盖样式。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanFormatSelectedTableCellRectangle()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        state.SelectTableCell(table, table.Rows[1].Cells[1], extendRange: true);

        state.SetSelectedFontFamily("Microsoft YaHei");
        state.SetSelectedFontSize(14);
        state.SetSelectedForeground("#112233");
        state.SetSelectedBackground("#ddeeff");
        state.ToggleSelectedBold();
        state.ToggleSelectedItalic();
        state.SetSelectedTextHorizontalAlignment(TextHorizontalAlignment.Center);
        state.SetSelectedTextVerticalAlignment(TextVerticalAlignment.Center);

        Assert.All(state.SelectedTableCells, cell =>
        {
            Assert.Equal("Microsoft YaHei", cell.FontFamily);
            Assert.Equal(14, cell.FontSize);
            Assert.Equal("#112233", cell.Foreground);
            Assert.Equal("#ddeeff", cell.Background);
            Assert.True(cell.Bold);
            Assert.True(cell.Italic);
            Assert.Equal(TextHorizontalAlignment.Center, cell.HorizontalAlignment);
            Assert.Equal(TextVerticalAlignment.Center, cell.VerticalAlignment);
        });
        string json = await state.SaveJsonAsync();
        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(loaded.Report, new ReportLayoutOptions());
        TableLayoutContent content = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components)).Content);
        Assert.All(new[] { content.Rows[0].Cells[0], content.Rows[0].Cells[1], content.Rows[1].Cells[0], content.Rows[1].Cells[1] }, cell =>
        {
            Assert.Equal("Microsoft YaHei", cell.FontFamily);
            Assert.Equal(14, cell.FontSize);
            Assert.Equal("#ddeeff", cell.Background);
            Assert.True(cell.Bold);
        });
    }

    /// <summary>
    /// 验证矩形单元格复制、粘贴和剪切保留内容与格式，并分别形成单个撤销步骤。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanCopyCutAndPasteTableCellRectangle()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        table.Rows[0].Cells[0].Foreground = "#123456";
        table.Rows[0].Cells[1].Bold = true;
        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        state.SelectTableCell(table, table.Rows[0].Cells[1], extendRange: true);

        state.CopySelection();
        state.SelectTableCell(table, table.Rows[1].Cells[0]);
        state.PasteSelection();

        Assert.Equal("列 1", table.Rows[1].Cells[0].Text);
        Assert.Equal("#123456", table.Rows[1].Cells[0].Foreground);
        Assert.Equal("列 2", table.Rows[1].Cells[1].Text);
        Assert.True(table.Rows[1].Cells[1].Bold);
        Assert.Equal(2, state.SelectedTableCells.Count);

        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal("[Data.Name]", table.Rows[1].Cells[0].Expression);
        Assert.Equal("[Data.Quantity]", table.Rows[1].Cells[1].Expression);

        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        state.SelectTableCell(table, table.Rows[0].Cells[1], extendRange: true);
        state.CutSelection();
        Assert.All(table.Rows[0].Cells.Take(2), cell =>
        {
            Assert.Empty(cell.Text);
            Assert.Null(cell.Expression);
        });
        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal("列 1", table.Rows[0].Cells[0].Text);
        Assert.Equal("列 2", table.Rows[0].Cells[1].Text);
    }

    /// <summary>
    /// 验证在跨行合并格内部插入或删除行会调整 RowSpan，而不会生成被覆盖的幽灵单元格。
    /// </summary>
    [Fact]
    public async Task DesignerStatePreservesMergedCellWhenInsertingAndRemovingRow()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell keeper = table.Rows[0].Cells[0];
        state.SelectTableCell(table, keeper);
        state.SelectTableCell(table, table.Rows[1].Cells[1], extendRange: true);
        Assert.True(state.MergeSelectedTableCells());

        state.InsertTableRow(table, 1);

        Assert.Equal(3, keeper.RowSpan);
        Assert.Equal(3, table.Rows.Count);
        Assert.Single(table.Rows[1].Cells);
        Assert.Equal(0, state.SelectedTableColumnIndex);
        TableRow inserted = table.Rows[1];
        state.RemoveTableRow(table, inserted);
        Assert.Equal(2, keeper.RowSpan);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(2, table.Rows[0].Cells.Count);
        Assert.Single(table.Rows[1].Cells);

        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal(3, table.Rows[0].Cells[0].RowSpan);
    }

    /// <summary>
    /// 验证在跨列合并格内部插入或删除列会调整 ColumnSpan，并同步维护 TableColumn 宽度集合。
    /// </summary>
    [Fact]
    public async Task DesignerStatePreservesMergedCellWhenInsertingAndRemovingColumn()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell keeper = table.Rows[0].Cells[0];
        state.SelectTableCell(table, keeper);
        state.SelectTableCell(table, table.Rows[1].Cells[1], extendRange: true);
        Assert.True(state.MergeSelectedTableCells());

        state.InsertTableColumn(table, 1);

        Assert.Equal(3, keeper.ColumnSpan);
        Assert.Equal(4, table.Columns.Count);
        Assert.Equal(2, table.Rows[0].Cells.Count);
        Assert.Single(table.Rows[1].Cells);
        Assert.Equal(table.Width, table.Columns.Sum(column => column.Width), 3);
        state.RemoveTableColumn(table, 1);
        Assert.Equal(2, keeper.ColumnSpan);
        Assert.Equal(3, table.Columns.Count);
        Assert.Equal(2, table.Rows[0].Cells.Count);
        Assert.Single(table.Rows[1].Cells);

        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal(3, table.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(4, table.Columns.Count);
    }

    /// <summary>
    /// 验证设计器列宽调整保持表格总宽、可保存并参与撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanResizeTableColumnAndUndo()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);

        state.UpdateTableColumnWidth(table, 1, 60);

        Assert.Collection(table.Columns,
            column => Assert.Equal(30, column.Width, 3),
            column => Assert.Equal(60, column.Width, 3),
            column => Assert.Equal(30, column.Width, 3));
        Assert.Equal(table.Width, table.Columns.Sum(column => column.Width), 3);
        string json = await state.SaveJsonAsync();
        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);
        TableObject loadedTable = Assert.IsType<TableObject>(loaded.SelectedBand!.Components.Single());
        Assert.Equal(60, loadedTable.Columns[1].Width, 3);

        await state.UndoAsync();

        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.All(table.Columns, column => Assert.Equal(40, column.Width, 3));

        state.CaptureEditSnapshot();
        state.PreviewTableColumnBoundary(table, 0, 40, 40, 10);
        state.CommitTableColumnResize();
        Assert.Equal([50d, 30d, 40d], table.Columns.Select(column => column.Width).ToArray());
        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.All(table.Columns, column => Assert.Equal(40, column.Width, 3));
    }

    /// <summary>
    /// 验证设计器可以编辑报表名称和数据源定义。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanEditAndUndoReportDataSources()
    {
        DesignerState state = new();
        ReportDataSource dataSource = state.Report.DataSources[0];

        state.SelectReport();
        state.UpdateReportName("销售报表");
        state.UpdateDataSourceName(dataSource, "Items");
        state.UpdateDataSourceKind(dataSource, ReportDataSourceKind.Json);
        state.UpdateDataSourceSource(dataSource, "[{\"Name\":\"钢笔\"}]");
        state.UpdateDataSourceQuery(dataSource, "items");

        Assert.Null(state.SelectedPage);
        Assert.True(state.HasUnsavedChanges);
        Assert.Equal("销售报表", state.Report.Name);
        Assert.Equal("Items", state.Report.DataSources[0].Name);

        string json = await state.SaveJsonAsync();
        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);

        Assert.Equal("销售报表", loaded.Report.Name);
        Assert.Equal("Items", loaded.Report.DataSources[0].Name);
        Assert.Equal("[{\"Name\":\"钢笔\"}]", loaded.Report.DataSources[0].Source);
        Assert.Equal("items", loaded.Report.DataSources[0].Query);

        await state.UndoAsync();

        Assert.Null(state.Report.DataSources[0].Query);
    }

    /// <summary>
    /// 验证设计器可以编辑图片来源类型和缩放方式。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanEditAndUndoPictureOptions()
    {
        DesignerState state = new();
        state.AddPicture();
        PictureObject picture = Assert.IsType<PictureObject>(state.SelectedComponent);

        state.UpdatePictureSourceKind(picture, PictureSourceKind.Url);
        state.UpdatePictureSizeMode(picture, PictureSizeMode.Cover);

        string json = await state.SaveJsonAsync();
        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);
        PictureObject loadedPicture = Assert.IsType<PictureObject>(loaded.SelectedBand!.Components.Single());

        Assert.Equal(PictureSourceKind.Url, loadedPicture.SourceKind);
        Assert.Equal(PictureSizeMode.Cover, loadedPicture.SizeMode);

        await state.UndoAsync();

        picture = Assert.IsType<PictureObject>(state.SelectedBand!.Components.Single());
        Assert.Equal(PictureSizeMode.Contain, picture.SizeMode);
    }

    /// <summary>
    /// 验证设计器支持添加架构承诺的所有组件并保存重新打开。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanAddAndReloadAllProductionComponents()
    {
        DesignerState state = new();

        state.AddText();
        state.AddPicture();
        state.AddTable();
        state.AddBarcode();
        state.AddChart();
        state.AddSubreport();

        string json = await state.SaveJsonAsync();

        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);

        Assert.Contains(loaded.SelectedBand!.Components, component => component is TextObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is PictureObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is TableObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is BarcodeObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is ChartObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is SubreportObject);
        Assert.Null(loaded.ErrorMessage);
    }

    /// <summary>
    /// 验证设计器支持组件拖动、缩放并参与撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanMoveResizeAndUndoComponent()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent component = state.SelectedComponent!;

        state.UpdateComponentBounds(component, 30, 1, 70, 16);

        Assert.Equal(30, component.Left);
        Assert.Equal(1, component.Top);
        Assert.Equal(70, component.Width);
        Assert.Equal(16, component.Height);

        await state.UndoAsync();

        component = Assert.Single(state.SelectedBand!.Components);
        Assert.Equal(10, component.Left);
        Assert.Equal(6, component.Top);
        Assert.Equal(45, component.Width);
        Assert.Equal(8, component.Height);
    }

    /// <summary>
    /// 验证指针拖动的“按下建快照—移动实时预览—松手后撤销”事务不会产生额外快照。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanUndoPointerMovePreviewAsSingleTransaction()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent component = state.SelectedComponent!;
        double originalLeft = component.Left;
        double originalTop = component.Top;

        state.CaptureEditSnapshot();
        state.PreviewMoveSelectedComponents(component, 36.5, 8.25);
        state.PreviewMoveSelectedComponents(component, 42.75, 9.5);

        Assert.Equal(42.75, component.Left);
        Assert.Equal(9.5, component.Top);

        await state.UndoAsync();

        component = Assert.Single(state.SelectedBand!.Components);
        Assert.Equal(originalLeft, component.Left);
        Assert.Equal(originalTop, component.Top);
    }

    /// <summary>
    /// 验证设计器可以维护报表级脚本和组件事件脚本。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanEditAndReloadScripts()
    {
        DesignerState state = new();
        state.UpdateReportScriptCode("var title = Report.Name;");
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);

        state.UpdateComponentScriptEvent(barcode, "BeforePrint", "Object.Name = \"Barcode1\";");
        state.UpdateComponentScriptEvent(barcode, "Click", "var value = Object.Name;");

        string json = await state.SaveJsonAsync();
        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);
        BarcodeObject loadedBarcode = Assert.IsType<BarcodeObject>(loaded.SelectedBand!.Components.Single());

        Assert.Equal("var title = Report.Name;", loaded.Report.ScriptCode);
        Assert.Equal("Object.Name = \"Barcode1\";", DesignerState.GetComponentScriptEventCode(loadedBarcode, "BeforePrint"));
        Assert.Equal("var value = Object.Name;", DesignerState.GetComponentScriptEventCode(loadedBarcode, "Click"));
    }

    /// <summary>
    /// 验证新增组件可以参与 HTML 预览和 PDF 导出。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanPreviewAndExportNewComponents()
    {
        DesignerState state = new();
        state.AddBarcode();
        state.AddChart();
        state.AddSubreport();

        string html = await state.PreviewHtmlAsync();
        string pdf = await state.ExportPdfDataUrlAsync();

        Assert.Contains("Code128", html, StringComparison.Ordinal);
        Assert.Contains("销售趋势", html, StringComparison.Ordinal);
        Assert.Contains("subreport.artsreport.json", html, StringComparison.Ordinal);
        Assert.Contains("<svg", html, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("data:application/pdf;base64,", pdf, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证 Code128 条码可以编码常用 ASCII 业务字符串，而不是降级为 Code39。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanRenderCode128BusinessValue()
    {
        DesignerState state = new();
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        barcode.Kind = BarcodeKind.Code128;
        barcode.Value = "ord-20260616-A1";

        string html = await state.PreviewHtmlAsync();
        string pdf = await state.ExportPdfDataUrlAsync();

        Assert.Contains("viewBox=\"0 0 200 64\"", html, StringComparison.Ordinal);
        Assert.Contains("ord-20260616-A1", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Code39 仅支持", html, StringComparison.Ordinal);
        Assert.StartsWith("data:application/pdf;base64,", pdf, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证 Code128 遇到暂不支持的控制字符时返回中文诊断。
    /// </summary>
    [Fact]
    public async Task DesignerStateReportsUnsupportedCode128Characters()
    {
        DesignerState state = new();
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        barcode.Kind = BarcodeKind.Code128;
        barcode.Value = "ORDER\t1001";

        string html = await state.PreviewHtmlAsync();

        Assert.Contains("Code128-B 当前支持 ASCII 32-126", html, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证内联子报表可以保存、重新打开，并在 HTML 预览和 PDF 导出中展开。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanRenderInlineSubreport()
    {
        DesignerState state = new();
        state.AddSubreport();
        SubreportObject subreport = Assert.IsType<SubreportObject>(state.SelectedComponent);
        subreport.Top = 6;
        subreport.Height = 24;
        subreport.InlineReport = CreateInlineSubreport("子报表明细");

        string json = await state.SaveJsonAsync();
        DesignerState loaded = new();
        await loaded.OpenJsonAsync(json);
        SubreportObject loadedSubreport = Assert.IsType<SubreportObject>(loaded.SelectedBand!.Components.Single());

        string html = await loaded.PreviewHtmlAsync();
        string pdf = await loaded.ExportPdfDataUrlAsync();

        Assert.NotNull(loadedSubreport.InlineReport);
        Assert.Contains("子报表明细", html, StringComparison.Ordinal);
        Assert.DoesNotContain("未提供内联报表", html, StringComparison.Ordinal);
        Assert.StartsWith("data:application/pdf;base64,", pdf, StringComparison.Ordinal);
        Assert.Null(loaded.ErrorMessage);
    }

    /// <summary>
    /// 验证布局层可以通过宿主解析函数展开外部子报表模板。
    /// </summary>
    [Fact]
    public async Task LayoutCanRenderResolvedExternalSubreport()
    {
        ReportDocument report = CreateReportWithSubreportReference("external-subreport.artsreport.json");
        ReportLayoutEngine layoutEngine = new();
        ReportLayoutDocument layout = await layoutEngine.LayoutAsync(report, new ReportLayoutOptions
        {
            ResolveSubreport = subreport => subreport.TemplateReference == "external-subreport.artsreport.json"
                ? CreateInlineSubreport("外部子报表内容")
                : null,
        });
        HtmlReportRenderer renderer = new();
        RenderResult result = await renderer.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Html,
            Title = report.Name,
        });

        string html = System.Text.Encoding.UTF8.GetString(result.Content);

        Assert.Contains("外部子报表内容", html, StringComparison.Ordinal);
        Assert.DoesNotContain("未提供内联报表或外部模板解析结果", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证外部子报表无法解析时返回明确诊断。
    /// </summary>
    [Fact]
    public async Task LayoutReportsMissingExternalSubreportResolver()
    {
        ReportDocument report = CreateReportWithSubreportReference("missing.artsreport.json");
        ReportLayoutEngine layoutEngine = new();
        ReportLayoutDocument layout = await layoutEngine.LayoutAsync(report, new ReportLayoutOptions());
        HtmlReportRenderer renderer = new();
        RenderResult result = await renderer.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Html,
            Title = report.Name,
        });

        string html = System.Text.Encoding.UTF8.GetString(result.Content);

        Assert.Contains("missing.artsreport.json", html, StringComparison.Ordinal);
        Assert.Contains("未提供内联报表或外部模板解析结果", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证 XML 模板可以保存并重新打开新增生产组件。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanSaveAndOpenXmlWithProductionComponents()
    {
        DesignerState state = new();
        state.AddBarcode();
        state.AddChart();
        state.AddSubreport();

        string xml = await state.SaveTemplateAsync("report.artsreport.xml");
        DesignerState loaded = new();
        await loaded.OpenTemplateAsync(xml, "report.artsreport.xml");

        Assert.Contains(loaded.SelectedBand!.Components, component => component is BarcodeObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is ChartObject);
        Assert.Contains(loaded.SelectedBand.Components, component => component is SubreportObject);
        Assert.Null(loaded.ErrorMessage);
    }

    /// <summary>
    /// 验证图表可以从数据源生成多行 SVG 图形。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanRenderChartFromDataSourceRows()
    {
        DesignerState state = new();
        ReportDataSource dataSource = state.Report.DataSources[0];
        state.UpdateDataSourceSource(dataSource, "[{\"Name\":\"一月\",\"Amount\":10},{\"Name\":\"二月\",\"Amount\":25},{\"Name\":\"三月\",\"Amount\":15}]");
        state.AddChart();

        string html = await state.PreviewHtmlAsync();

        Assert.Contains("销售趋势", html, StringComparison.Ordinal);
        Assert.Contains("<rect", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("无图表数据", html, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证 EAN-13 条码可以生成固定长度模块并导出 PDF。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanRenderEan13Barcode()
    {
        DesignerState state = new();
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        barcode.Kind = BarcodeKind.Ean13;
        barcode.Value = "690123456789";

        string html = await state.PreviewHtmlAsync();
        string pdf = await state.ExportPdfDataUrlAsync();

        Assert.Contains("EAN", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("690123456789", html, StringComparison.Ordinal);
        Assert.StartsWith("data:application/pdf;base64,", pdf, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证设计器可以生成可下载的 XLSX 数据地址。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesignerStateCanExportXlsxDataUrl(bool fitToPage)
    {
        DesignerState state = new();

        string xlsx = fitToPage ? await state.ExportXlsxDataUrlAsync(true) : await state.ExportXlsxDataUrlAsync();

        Assert.StartsWith("data:application/vnd.openxmlformats-officedocument.spreadsheetml.sheet;base64,", xlsx, StringComparison.Ordinal);
        XlsxSchemaValidationTests.AssertPrintPolicy(Convert.FromBase64String(xlsx[(xlsx.IndexOf(',') + 1)..]), fitToPage);
        Assert.Null(state.ErrorMessage);
    }
    /// <summary>
    /// 验证短文本 QR Code 可以生成二维矩阵 SVG 和 PDF。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanRenderQrCodeMatrix()
    {
        DesignerState state = new();
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        barcode.Kind = BarcodeKind.QrCode;
        barcode.Value = "ORDER-1001";
        barcode.Width = 24;
        barcode.Height = 24;

        string html = await state.PreviewHtmlAsync();
        string pdf = await state.ExportPdfDataUrlAsync();

        Assert.Contains("viewBox=\"0 0 21 21\"", html, StringComparison.Ordinal);
        Assert.Contains("ORDER-1001", html, StringComparison.Ordinal);
        Assert.DoesNotContain("稳定预览矩阵", html, StringComparison.Ordinal);
        Assert.StartsWith("data:application/pdf;base64,", pdf, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证较长文本 QR Code 可以使用更高版本矩阵渲染。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanRenderLongQrCodeMatrix()
    {
        DesignerState state = new();
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        barcode.Kind = BarcodeKind.QrCode;
        barcode.Value = new string('Q', 100);
        barcode.Width = 36;
        barcode.Height = 36;

        string html = await state.PreviewHtmlAsync();
        string pdf = await state.ExportPdfDataUrlAsync();

        Assert.Contains("viewBox=\"0 0 37 37\"", html, StringComparison.Ordinal);
        Assert.Contains(new string('Q', 40), html, StringComparison.Ordinal);
        Assert.StartsWith("data:application/pdf;base64,", pdf, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证默认低纠错 QR Code 可跨过原第 16 版上限，到第 40 版超出一个字节时显示诊断。
    /// </summary>
    [Fact]
    public async Task DesignerStateReportsQrCodeCapacityLimit()
    {
        DesignerState state = new();
        state.AddBarcode();
        BarcodeObject barcode = Assert.IsType<BarcodeObject>(state.SelectedComponent);
        barcode.Kind = BarcodeKind.QrCode;
        // 第 16 版低纠错共有 589 个数据码字，字节模式保留模式及长度信息后可装入 586 字节。
        barcode.Value = new string('A', 586);

        string html = await state.PreviewHtmlAsync();
        Assert.Contains("viewBox=\"0 0 81 81\"", html, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);

        barcode.Value += "A";
        html = await state.PreviewHtmlAsync();
        Assert.Contains("viewBox=\"0 0 85 85\"", html, StringComparison.Ordinal);

        barcode.Value = new string('A', 2953);
        html = await state.PreviewHtmlAsync();
        Assert.Contains("viewBox=\"0 0 177 177\"", html, StringComparison.Ordinal);
        barcode.Value += "A";
        html = await state.PreviewHtmlAsync();
        Assert.Contains("Low 纠错等级下最多支持 Version 40 的 2953 字节", html, StringComparison.Ordinal);
        Assert.DoesNotContain("viewBox=\"0 0 177 177\"", html, StringComparison.Ordinal);
        Assert.Null(state.ErrorMessage);
    }

    /// <summary>
    /// 验证 Ctrl/Shift 多选后可以相对主选组件左对齐，并通过一次撤销恢复。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanMultiSelectAlignAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 12, 6, 45, 8);
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.UpdateComponentBounds(second, 36, 20, 50, 24);

        state.SelectComponent(first);
        state.SelectComponent(second, true);
        state.AlignSelectedComponents(ComponentAlignment.Left);

        Assert.Equal(2, state.SelectedComponents.Count);
        Assert.Equal(second.Left, first.Left);
        await state.UndoAsync();
        Assert.Equal(12, state.SelectedBand!.Components[0].Left);
    }

    /// <summary>
    /// 验证画布拖动启用网格吸附时使用 2.5 毫米网格，关闭后保留精确位置。
    /// </summary>
    [Fact]
    public void DesignerStateCanvasPreviewSupportsOptionalGridSnap()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent component = state.SelectedComponent!;

        state.PreviewComponentBounds(component, 11.2, 6.4, 46.1, 9.1);
        Assert.Equal(10, component.Left);
        Assert.Equal(7.5, component.Top);

        state.IsGridSnapEnabled = false;
        state.PreviewComponentBounds(component, 11.2, 6.4, 46.1, 9.1);
        Assert.Equal(11.2, component.Left);
        Assert.Equal(6.4, component.Top);
    }
    /// <summary>
    /// 验证三个组件可以水平等距分布，并保持首尾组件位置不变。
    /// </summary>
    [Fact]
    public void DesignerStateCanDistributeComponentsHorizontally()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 10, 6, 20, 8);
        state.AddText();
        ReportComponent middle = state.SelectedComponent!;
        state.UpdateComponentBounds(middle, 35, 6, 20, 8);
        state.AddText();
        ReportComponent last = state.SelectedComponent!;
        state.UpdateComponentBounds(last, 90, 6, 20, 8);

        state.SelectComponent(first);
        state.SelectComponent(middle, true);
        state.SelectComponent(last, true);
        state.DistributeSelectedComponents(ComponentDistribution.Horizontal);

        Assert.Equal(10, first.Left);
        Assert.Equal(50, middle.Left);
        Assert.Equal(90, last.Left);
    }

    /// <summary>
    /// 验证删除命令会删除全部选中组件，并可通过一次撤销完整恢复。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanDeleteMultipleComponentsAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.DeleteSelectedComponent();

        Assert.Empty(state.SelectedBand!.Components);
        Assert.Empty(state.SelectedComponents);
        await state.UndoAsync();
        Assert.Equal(2, state.SelectedBand!.Components.Count);
    }
    /// <summary>
    /// 验证框选会选择所有与矩形相交的组件，并支持反向拖动和追加选择。
    /// </summary>
    [Fact]
    public void DesignerStateCanSelectComponentsWithMarqueeRectangle()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 10, 6, 20, 8);
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.UpdateComponentBounds(second, 50, 20, 20, 10);
        state.AddBarcode();
        ReportComponent third = state.SelectedComponent!;
        state.UpdateComponentBounds(third, 100, 40, 20, 10);

        ReportBand band = state.SelectedBand!;
        state.SelectComponentsInRectangle(band, 80, 35, -75, -34, false);

        Assert.Equal(2, state.SelectedComponents.Count);
        Assert.Contains(first, state.SelectedComponents);
        Assert.Contains(second, state.SelectedComponents);
        Assert.DoesNotContain(third, state.SelectedComponents);

        state.SelectComponentsInRectangle(band, 95, 0, 30, 25, true);
        Assert.Equal(3, state.SelectedComponents.Count);
        Assert.Same(third, state.SelectedComponent);
    }
    /// <summary>
    /// 验证等间距吸附会把移动对象放到两固定对象正中，并返回可绘制的两侧间距边界。
    /// </summary>
    [Fact]
    public void DesignerSnapEngineFindsEqualGapBetweenTwoObjects()
    {
        bool snapped = DesignerSnapEngine.TryFindEqualGapOffset(14.2, 10, [new DesignerAxisBounds(0, 10), new DesignerAxisBounds(40, 10)], 6, out DesignerEqualGapSnap result);

        Assert.True(snapped);
        Assert.Equal(5.8, result.Offset, precision: 6);
        Assert.Equal(10, result.LeadingEnd);
        Assert.Equal(40, result.TrailingStart);
        Assert.Equal(10, result.Gap);
        Assert.False(DesignerSnapEngine.TryFindEqualGapOffset(0, 50, [new DesignerAxisBounds(0, 10), new DesignerAxisBounds(40, 10)], 100, out _));
    }
    /// <summary>
    /// 验证智能参考线会从边缘和中心锚点中选择容差内最近轴，并拒绝超出容差的候选。
    /// </summary>
    [Fact]
    public void DesignerSnapEngineFindsNearestEdgeOrCenterAxis()
    {
        bool snapped = DesignerSnapEngine.TryFindNearestOffset([10, 20, 30], [50, 21.2, 8], 1.5, out double offset, out double guide);

        Assert.True(snapped);
        Assert.Equal(1.2, offset, precision: 6);
        Assert.Equal(21.2, guide, precision: 6);
        Assert.False(DesignerSnapEngine.TryFindNearestOffset([10, 20, 30], [50], 1.5, out _, out _));
    }
    /// <summary>
    /// 验证对象树从非当前页面触发图层命令时，会作用于组件所属 Band 并可单步撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateObjectTreeLayerCommandTargetsOwningBandAndCanUndo()
    {
        DesignerState state = new();
        ReportPage secondPage = new() { Name = "Page2" };
        ReportBand secondBand = new() { Name = "Data2", Kind = ReportBandKind.Data, Height = 30 };
        TextObject first = new() { Name = "First" };
        TextObject second = new() { Name = "Second" };
        TextObject third = new() { Name = "Third" };
        secondBand.Components.Add(first);
        secondBand.Components.Add(second);
        secondBand.Components.Add(third);
        secondPage.Bands.Add(secondBand);
        state.Report.Pages.Add(secondPage);

        state.SelectComponent(first);
        state.ChangeSelectedComponentLayer(ComponentLayerOperation.BringForward);

        Assert.Equal(["Second", "First", "Third"], secondBand.Components.Select(component => component.Name));
        Assert.Same(secondPage, state.SelectedPage);
        await state.UndoAsync();
        Assert.Equal(["First", "Second", "Third"], state.Report.Pages[1].Bands[0].Components.Select(component => component.Name));
    }
    /// <summary>
    /// 验证对象树选择其他页面的组件时会同步页面、Band 和属性选择，切换父节点会清理组件多选。
    /// </summary>
    [Fact]
    public void DesignerStateObjectTreeSelectionSynchronizesFullHierarchy()
    {
        DesignerState state = new();
        ReportPage secondPage = new() { Name = "Page2" };
        ReportBand secondBand = new() { Name = "Data2", Kind = ReportBandKind.Data, Height = 30 };
        TextObject secondText = new() { Name = "SecondPageText", Text = "第二页" };
        secondBand.Components.Add(secondText);
        secondPage.Bands.Add(secondBand);
        state.Report.Pages.Add(secondPage);

        state.SelectComponent(secondText);

        Assert.Same(secondPage, state.SelectedPage);
        Assert.Same(secondBand, state.SelectedBand);
        Assert.Same(secondText, state.SelectedComponent);
        Assert.Single(state.SelectedComponents);
        state.SelectPage(secondPage);
        Assert.Null(state.SelectedBand);
        Assert.Null(state.SelectedComponent);
        Assert.Empty(state.SelectedComponents);
        state.SelectReport();
        Assert.Null(state.SelectedPage);
        Assert.Empty(state.SelectedComponents);
    }
    /// <summary>
    /// 验证右键菜单“复制一份”所使用的深拷贝链路会保留锁定和隐藏状态，并可单步撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateDuplicatePreservesProtectionFlagsAndCanUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent source = state.SelectedComponent!;
        state.UpdateComponentProtection(source, isLocked: true, isVisible: false);

        state.DuplicateSelectedComponents();

        Assert.Equal(2, state.SelectedBand!.Components.Count);
        ReportComponent duplicate = state.SelectedBand.Components.Last();
        Assert.NotEqual(source.Id, duplicate.Id);
        Assert.True(duplicate.IsLocked);
        Assert.False(duplicate.IsVisible);
        await state.UndoAsync();
        Assert.Single(state.SelectedBand!.Components);
    }
    /// <summary>
    /// 验证锁定组件仍可选中但不能移动、缩放或删除，隐藏状态可以撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateProtectsLockedComponentsAndCanUndoVisibility()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent component = state.SelectedComponent!;
        state.UpdateComponentBounds(component, 10, 6, 20, 8);
        state.UpdateComponentProtection(component, isLocked: true, isVisible: false);

        state.MoveComponent(component, 30, 20);
        state.ResizeComponent(component, 50, 20);
        state.NudgeSelectedComponents(5, 5);
        state.DeleteSelectedComponent();

        Assert.Equal(10, component.Left);
        Assert.Equal(6, component.Top);
        Assert.Equal(20, component.Width);
        Assert.Equal(8, component.Height);
        Assert.Contains(component, state.SelectedBand!.Components);
        Assert.False(component.IsVisible);
        Assert.True(component.IsLocked);

        await state.UndoAsync();
        component = Assert.Single(state.SelectedBand!.Components);
        Assert.True(component.IsVisible);
        Assert.False(component.IsLocked);
    }
    /// <summary>
    /// 验证画布原位编辑覆盖常用文本类组件，并且文本表达式编辑可以单步撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateInlineEditSupportsCommonTextComponentsAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Expression = "[Fields.OldName]";
        state.UpdateComponentInlineText(text, "[Fields.NewName]");
        Assert.Equal("[Fields.NewName]", text.Expression);
        Assert.Equal("[Fields.NewName]", DesignerState.GetInlineEditText(text));

        state.AddRichText();
        RichTextObject richText = Assert.IsType<RichTextObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(richText, "新的富文本");
        Assert.Equal("新的富文本", richText.Content);

        state.AddCheckBox();
        CheckBoxObject checkBox = Assert.IsType<CheckBoxObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(checkBox, "是否启用");
        Assert.Equal("是否启用", checkBox.Text);

        state.AddChart();
        ChartObject chart = Assert.IsType<ChartObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(chart, "销售趋势");
        Assert.Equal("销售趋势", chart.Title);

        state.AddMatrix();
        MatrixObject matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(matrix, "地区 / 月份");
        Assert.Equal("地区 / 月份", matrix.CornerText);
        Assert.True(DesignerState.CanInlineEdit(matrix));

        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedBand!.Components.Last());
        Assert.NotEqual("地区 / 月份", matrix.CornerText);
    }

    /// <summary>
    /// 验证表格画布原位编辑会区分静态标题与表达式，并保持单步撤销语义。
    /// </summary>
    [Fact]
    public async Task DesignerStateInlineEditUpdatesTableCellTextOrExpressionAndUndo()
    {
        DesignerState state = new();
        state.AddTable();
        TableObject table = Assert.IsType<TableObject>(state.SelectedComponent);
        TableCell titleCell = table.Rows[0].Cells[0];
        TableCell expressionCell = table.Rows[1].Cells[0];

        state.UpdateTableCellInlineText(table, titleCell, "商品名称");
        state.UpdateTableCellInlineText(table, expressionCell, "[Fields.ProductName]");

        Assert.Equal("商品名称", titleCell.Text);
        Assert.Null(titleCell.Expression);
        Assert.Equal("[Fields.ProductName]", expressionCell.Expression);
        Assert.Equal("[Fields.ProductName]", DesignerState.GetTableCellInlineEditText(expressionCell));

        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedBand!.Components.Single());
        Assert.Equal("[Data.Name]", table.Rows[1].Cells[0].Expression);
        Assert.Equal("商品名称", table.Rows[0].Cells[0].Text);
    }

    /// <summary>
    /// 验证 Matrix 画布可直接编辑角标题、维度、聚合值和合计标题。
    /// </summary>
    [Fact]
    public async Task DesignerStateInlineEditUpdatesMatrixSemanticRegionsAndUndo()
    {
        DesignerState state = new();
        state.AddMatrix();
        MatrixObject matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);

        state.UpdateMatrixInlineText(matrix, MatrixInlineEditTarget.Corner, "地区");
        state.UpdateMatrixInlineText(matrix, MatrixInlineEditTarget.RowDimension, "[Fields.Region]");
        state.UpdateMatrixInlineText(matrix, MatrixInlineEditTarget.ColumnDimension, "[Fields.Quarter]");
        state.UpdateMatrixInlineText(matrix, MatrixInlineEditTarget.Value, "[Fields.Sales]");
        state.UpdateMatrixInlineText(matrix, MatrixInlineEditTarget.Total, "总计");

        Assert.Equal("地区", matrix.CornerText);
        Assert.Equal("[Fields.Region]", matrix.RowExpression);
        Assert.Equal("[Fields.Quarter]", matrix.ColumnExpression);
        Assert.Equal("[Fields.Sales]", matrix.ValueExpression);
        Assert.Equal("总计", DesignerState.GetMatrixInlineEditText(matrix, MatrixInlineEditTarget.Total));

        await state.UndoAsync();
        matrix = Assert.IsType<MatrixObject>(state.SelectedBand!.Components.Single());
        Assert.Equal("合计", matrix.TotalText);
        Assert.Equal("[Fields.Sales]", matrix.ValueExpression);
    }
    /// <summary>
    /// 验证多选组件可以整体迁移到另一报表带，并保持间距、选择和单步撤销语义。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanMoveSelectedComponentsAcrossBandsAndUndo()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand source = state.SelectedBand!;
        ReportBand target = state.SelectedPage!.Bands[1];
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 10, 6, 20, 8);
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.UpdateComponentBounds(second, 40, 8, 20, 8);
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.CaptureEditSnapshot();
        state.MoveSelectedComponentsToBand(source, target, first, 15, 10);

        Assert.DoesNotContain(first, source.Components);
        Assert.DoesNotContain(second, source.Components);
        Assert.Contains(first, target.Components);
        Assert.Contains(second, target.Components);
        Assert.Equal(15, first.Left);
        Assert.Equal(45, second.Left);
        Assert.Equal(10, first.Top);
        Assert.Equal(12, second.Top);
        Assert.Same(target, state.SelectedBand);
        Assert.Equal(2, state.SelectedComponents.Count);

        await state.UndoAsync();
        source = state.SelectedPage!.Bands[0];
        target = state.SelectedPage.Bands[1];
        Assert.Equal(2, source.Components.Count);
        Assert.Empty(target.Components);
        Assert.Same(source, state.SelectedBand);
        Assert.Equal(2, state.SelectedComponents.Count);
        Assert.Equal(second.Id, state.SelectedComponent!.Id);

        await state.RedoAsync();
        target = state.SelectedPage.Bands[1];
        Assert.Empty(state.SelectedPage.Bands[0].Components);
        Assert.Equal(2, target.Components.Count);
        Assert.Same(target, state.SelectedBand);
        Assert.Equal(2, state.SelectedComponents.Count);
        Assert.Equal(second.Id, state.SelectedComponent!.Id);
    }
    /// <summary>
    /// 验证多选拖动保持组件间距，并使用整组外接矩形限制画布边界。
    /// </summary>
    [Fact]
    public void DesignerStateCanMoveMultipleComponentsAsGroup()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 10, 6, 20, 8);
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.UpdateComponentBounds(second, 40, 8, 20, 8);
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.PreviewMoveSelectedComponents(first, -20, -20);

        Assert.Equal(0, first.Left);
        Assert.Equal(30, second.Left);
        Assert.Equal(0, first.Top);
        Assert.Equal(2, second.Top);
    }

    /// <summary>
    /// 验证全选和键盘微调作用于整个报表带，并可以一次撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanSelectAllNudgeAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        state.AddPicture();
        double[] originalLeft = state.SelectedBand!.Components.Select(component => component.Left).ToArray();

        state.SelectAllComponentsInSelectedBand();
        state.NudgeSelectedComponents(1, 0);

        Assert.Equal(state.SelectedBand.Components.Count, state.SelectedComponents.Count);
        Assert.Equal(originalLeft[0] + 1, state.SelectedBand.Components[0].Left);
        Assert.Equal(originalLeft[1] + 1, state.SelectedBand.Components[1].Left);
        await state.UndoAsync();
        Assert.Equal(originalLeft, state.SelectedBand!.Components.Select(component => component.Left).ToArray());
    }
    /// <summary>
    /// 验证复制粘贴执行深拷贝、生成新标识与唯一名称，并可通过一次撤销恢复。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanCopyPasteDeepCloneAndUndo()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddTable();
        TableObject source = Assert.IsType<TableObject>(state.SelectedComponent);
        source.Name = "OrderTable";
        source.Rows[0].Cells[0].Text = "原始内容";
        source.ScriptEvents.Add(new ReportScriptEventBinding { EventName = "BeforePrint", Code = "var x = 1;" });
        string sourceId = source.Id;

        state.CopySelectedComponents();
        state.PasteCopiedComponents();

        TableObject copy = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.NotSame(source, copy);
        Assert.NotSame(source.Rows[0], copy.Rows[0]);
        Assert.NotEqual(sourceId, copy.Id);
        Assert.Equal("OrderTableCopy", copy.Name);
        Assert.Equal("原始内容", copy.Rows[0].Cells[0].Text);
        Assert.Equal(source.Left + 5, copy.Left);
        copy.Rows[0].Cells[0].Text = "副本内容";
        Assert.Equal("原始内容", source.Rows[0].Cells[0].Text);

        await state.UndoAsync();
        Assert.Single(state.SelectedBand!.Components);
    }

    /// <summary>
    /// 验证连续粘贴使用级联偏移和不重复名称。
    /// </summary>
    [Fact]
    public void DesignerStatePasteUsesCascadeOffsetAndUniqueNames()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        TextObject source = Assert.IsType<TextObject>(state.SelectedComponent);
        source.Name = "Title";
        state.CopySelectedComponents();

        state.PasteCopiedComponents();
        TextObject firstCopy = Assert.IsType<TextObject>(state.SelectedComponent);
        state.PasteCopiedComponents();
        TextObject secondCopy = Assert.IsType<TextObject>(state.SelectedComponent);

        Assert.Equal("TitleCopy", firstCopy.Name);
        Assert.Equal("TitleCopy2", secondCopy.Name);
        Assert.Equal(source.Left + 5, firstCopy.Left);
        Assert.Equal(source.Left + 10, secondCopy.Left);
    }
    /// <summary>验证剪切会保护锁定组件、保留深拷贝剪贴板，并支持撤销后继续粘贴。</summary>
    [Fact]
    public async Task DesignerStateCanCutUndoAndPasteComponents()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        TextObject source = Assert.IsType<TextObject>(state.SelectedComponent);
        source.Name = "CutText";
        source.Text = "剪切内容";

        state.CutSelectedComponents();

        Assert.Empty(state.SelectedBand!.Components);
        Assert.True(state.CanPasteComponents);
        await state.UndoAsync();
        Assert.Single(state.SelectedBand!.Components);
        state.PasteCopiedComponents();
        TextObject pasted = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("CutTextCopy", pasted.Name);
        Assert.Equal("剪切内容", pasted.Text);

        pasted.IsLocked = true;
        state.CutSelectedComponents();
        Assert.Contains(pasted, state.SelectedBand.Components);
        Assert.Equal("锁定组件不能剪切。", state.StatusMessage);
    }
    /// <summary>
    /// 验证多选图层操作保持内部相对顺序，并支持一次撤销。
    /// </summary>
    [Fact]
    public async Task DesignerStateCanChangeMultipleComponentLayersAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent middle = state.SelectedComponent!;
        state.AddBarcode();
        ReportComponent last = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(middle, true);

        state.ChangeSelectedComponentLayer(ComponentLayerOperation.BringToFront);

        Assert.Equal([last, first, middle], state.SelectedBand!.Components);
        await state.UndoAsync();
        Assert.Equal([first.Name, middle.Name, last.Name], state.SelectedBand!.Components.Select(component => component.Name));
    }

    /// <summary>
    /// 验证重叠坐标可以从顶层开始循环选择所有命中组件。
    /// </summary>
    [Fact]
    public void DesignerStateCanCycleOverlappingComponentSelection()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent bottom = state.SelectedComponent!;
        state.UpdateComponentBounds(bottom, 10, 5, 30, 10);
        state.AddPicture();
        ReportComponent top = state.SelectedComponent!;
        state.UpdateComponentBounds(top, 10, 5, 30, 10);

        state.SelectBand(state.SelectedBand!);
        state.CycleComponentSelectionAt(state.SelectedBand!, 15, 8);
        Assert.Same(top, state.SelectedComponent);
        state.CycleComponentSelectionAt(state.SelectedBand!, 15, 8);
        Assert.Same(bottom, state.SelectedComponent);
    }

    /// <summary>
    /// 验证画布 Band 轨道直接选中目标 Band，并清除组件级选择以切换属性面板上下文。
    /// </summary>
    [Fact]
    public void DesignerStateCanSelectBandFromCanvasRail()
    {
        DesignerState state = new();
        ReportBand dataBand = state.SelectedBand!;
        state.AddText();
        Assert.NotNull(state.SelectedComponent);
        Assert.Single(state.SelectedComponents);

        ReportBand pageFooter = state.SelectedPage!.Bands.Single(band => band.Kind == ReportBandKind.PageFooter);
        state.SelectBand(pageFooter);

        Assert.Same(pageFooter, state.SelectedBand);
        Assert.Same(state.SelectedPage, state.Report.Pages.Single(page => page.Bands.Contains(pageFooter)));
        Assert.Null(state.SelectedComponent);
        Assert.Empty(state.SelectedComponents);
        Assert.NotSame(dataBand, state.SelectedBand);
    }
    /// <summary>
    /// 验证统一视口限制缩放范围，并保持毫米与像素换算可逆。
    /// </summary>
    [Fact]
    public void DesignerViewportStateSupportsBoundedCoordinateConversion()
    {
        DesignerViewportState viewport = new();
        int changedCount = 0;
        viewport.Changed += () => changedCount++;

        viewport.SetZoom(200);
        double pixels = viewport.ToPixels(10);
        Assert.Equal(64, pixels);
        Assert.Equal(10, viewport.ToMillimeters(pixels));
        viewport.SetZoom(500);
        Assert.Equal(400, viewport.ZoomPercent);
        viewport.SetZoom(10);
        Assert.Equal(25, viewport.ZoomPercent);
        Assert.Equal(3, changedCount);

        viewport.FitPageWidth(720, 210);
        Assert.InRange(viewport.ZoomPercent, 99, 101);
        viewport.FitWholePage(720, 600, 210, 297);
        Assert.InRange(viewport.ZoomPercent, 57, 59);
    }

    /// <summary>
    /// 验证视口缩放变化会通知设计器刷新，但不会把缩放写入报表模板。
    /// </summary>
    [Fact]
    public async Task DesignerViewportZoomIsTransientDesignerState()
    {
        DesignerState state = new();
        int changedCount = 0;
        state.Changed += () => changedCount++;
        state.Viewport.SetZoom(150);

        string json = await state.SaveJsonAsync();

        Assert.Equal(150, state.Viewport.ZoomPercent);
        Assert.True(changedCount > 0);
        Assert.DoesNotContain("zoomPercent", json, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>验证多选组件可以匹配主选组件尺寸，并通过一次撤销恢复。</summary>
    [Fact]
    public async Task DesignerStateCanMatchSelectedComponentSizeAndUndo()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 10, 5, 20, 8);
        state.AddPicture();
        ReportComponent anchor = state.SelectedComponent!;
        state.UpdateComponentBounds(anchor, 40, 5, 60, 15);
        state.SelectComponent(first);
        state.SelectComponent(anchor, true);

        state.MatchSelectedComponentSize(ComponentSizeMatch.Both);
        Assert.Equal(anchor.Width, first.Width);
        Assert.Equal(anchor.Height, first.Height);
        await state.UndoAsync();
        Assert.Equal(20, state.SelectedBand!.Components[0].Width);
    }

    /// <summary>验证多选通用属性可以批量更新且不会修改组件专有属性。</summary>
    [Fact]
    public void DesignerStateCanBatchUpdateCommonProperties()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.UpdateSelectedCommonProperties(canGrow: true, canShrink: true, styleName: "Emphasis", updateStyleName: true);

        Assert.All(state.SelectedComponents, component => Assert.True(component.CanGrow));
        Assert.All(state.SelectedComponents, component => Assert.True(component.CanShrink));
        Assert.All(state.SelectedComponents, component => Assert.Equal("Emphasis", component.StyleName));
    }
    /// <summary>验证数据字段架构可维护并能生成可执行字段表达式文本。</summary>
    [Fact]
    public void DesignerStateCanManageAndBindDataFields()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];

        state.AddDataField(source);
        ReportDataField field = Assert.Single(source.Fields);
        state.UpdateDataField(field, item => { item.Name = "CustomerName"; item.DisplayName = "客户名称"; item.DataType = "String"; });
        state.AddDataFieldText(source, field);

        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("[Data.CustomerName]", text.Expression);
        Assert.Equal("客户名称", text.Text);
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>验证字段改名只级联当前数据源作用域，并覆盖 Band、组件、计算字段和关系复合键。</summary>
    [Fact]
    public async Task DesignerStateRenamesDataFieldReferencesAndUndo()
    {
        DesignerState state = new();
        ReportDataSource orders = state.Report.DataSources[0];
        orders.Name = "Orders";
        ReportDataField amount = new() { Name = "Amount" };
        orders.Fields.Add(amount);
        orders.Fields.Add(new ReportDataField { Name = "Tax", Expression = "[Fields.Amount] * 0.1" });
        ReportDataSource other = new() { Name = "Other", Fields = [new ReportDataField { Name = "Amount" }] };
        state.Report.DataSources.Add(other);
        ReportBand dataBand = state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        dataBand.DataSourceName = "Orders";
        dataBand.FilterExpression = "[Fields.Amount] > 0";
        dataBand.Components.Add(new MatrixObject { Name = "FilteredMatrix", DataSourceName = "Orders", FilterExpression = "[Fields.Amount] > 0" });
        dataBand.Components.Add(new MatrixObject { Name = "ForeignMatrix", DataSourceName = "Other", FilterExpression = "[Fields.Amount] > 0" });
        dataBand.Sorts.Add(new ReportSortDefinition { Expression = "Amount" });
        dataBand.Components.Add(new TextObject { Name = "AmountText", Expression = "[Fields.Amount]" });
        dataBand.Components.Add(new TableObject { Name = "Table1", Rows = [new TableRow { Cells = [new TableCell { Expression = "[Fields.Amount]" }] }] });
        dataBand.Components.Add(new ChartObject
        {
            Name = "Chart1", DataSourceName = "Orders", ValueExpression = "[Fields.Amount]",
            Series =
            [
                new ChartSeriesDefinition { Name = "订单", CategoryExpression = "[Fields.Amount]", ValueExpression = "[Fields.Amount]" },
                new ChartSeriesDefinition { Name = "其他", DataSourceName = "Other", CategoryExpression = "[Fields.Amount]", ValueExpression = "[Fields.Amount]" },
            ],
        });
        state.Report.DataRelations.Add(new ReportDataRelation { Name = "OrderDetail", ParentDataSourceName = "Orders", ChildDataSourceName = "Other", ParentColumns = "Id,Amount", ChildColumns = "Id,Amount" });

        state.UpdateDataFieldName(orders, amount, "Total");

        Assert.Equal("[Fields.Total] > 0", dataBand.Components.OfType<MatrixObject>().Single(matrix => matrix.Name == "FilteredMatrix").FilterExpression);
        Assert.Equal("[Fields.Amount] > 0", dataBand.Components.OfType<MatrixObject>().Single(matrix => matrix.Name == "ForeignMatrix").FilterExpression);

        Assert.Equal("[Fields.Total] * 0.1", orders.Fields.Single(field => field.Name == "Tax").Expression);
        Assert.Equal("[Fields.Total] > 0", dataBand.FilterExpression);
        Assert.Equal("Total", Assert.Single(dataBand.Sorts).Expression);
        Assert.Equal("[Fields.Total]", Assert.IsType<TextObject>(dataBand.Components.Single(component => component.Name == "AmountText")).Expression);
        Assert.Equal("[Fields.Total]", Assert.IsType<TableObject>(dataBand.Components.Single(component => component.Name == "Table1")).Rows[0].Cells[0].Expression);
        ChartObject chart = Assert.IsType<ChartObject>(dataBand.Components.Single(component => component.Name == "Chart1"));
        Assert.Equal("[Fields.Total]", chart.ValueExpression);
        Assert.Equal("[Fields.Total]", chart.Series[0].CategoryExpression);
        Assert.Equal("[Fields.Total]", chart.Series[0].ValueExpression);
        Assert.Equal("[Fields.Amount]", chart.Series[1].CategoryExpression);
        Assert.Equal("[Fields.Amount]", chart.Series[1].ValueExpression);
        Assert.Equal("Id,Total", Assert.Single(state.Report.DataRelations).ParentColumns);
        Assert.Equal("Id,Amount", Assert.Single(state.Report.DataRelations).ChildColumns);
        Assert.Equal("Amount", other.Fields[0].Name);

        await state.UndoAsync();
        Assert.Equal("Amount", state.Report.DataSources.Single(source => source.Name == "Orders").Fields[0].Name);
        Assert.Equal("[Fields.Amount] > 0", state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data).Components.OfType<MatrixObject>().Single(matrix => matrix.Name == "FilteredMatrix").FilterExpression);
        Assert.Equal("[Fields.Amount]", Assert.IsType<TextObject>(state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data).Components.Single(component => component.Name == "AmountText")).Expression);
    }

    /// <summary>验证删除数据源会同步清理 Band、递归组件和关系引用，并可一次撤销恢复。</summary>
    [Fact]
    public async Task DesignerStateRemovesDataSourceReferencesAndUndo()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];
        source.Name = "Orders";
        state.Report.DataSources.Add(new ReportDataSource { Name = "Keep" });
        ReportBand dataBand = state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        dataBand.DataSourceName = "Orders";
        ChartObject chart = new() { Name = "Chart1", DataSourceName = "Keep", Series = [new ChartSeriesDefinition { Name = "订单", DataSourceName = "Orders", ValueExpression = "[Fields.Amount]" }] };
        ContainerObject container = new() { Name = "Container1", Components = [new MatrixObject { Name = "Matrix1", DataSourceName = "Orders" }, chart] };
        dataBand.Components.Add(container);
        state.Report.DataRelations.Add(new ReportDataRelation { Name = "Relation1", ParentDataSourceName = "Orders", ChildDataSourceName = "Keep" });

        state.RemoveDataSource(source);

        Assert.Null(dataBand.DataSourceName);
        Assert.Null(Assert.IsType<MatrixObject>(container.Components[0]).DataSourceName);
        Assert.Null(chart.Series[0].DataSourceName);
        Assert.Empty(state.Report.DataRelations);
        await state.UndoAsync();
        Assert.Contains(state.Report.DataSources, item => item.Name == "Orders");
        Assert.Equal("Orders", state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data).DataSourceName);
        Assert.Single(state.Report.DataRelations);
    }


    /// <summary>验证字段可拖放到指定 Band，并按设计器网格吸附放置。</summary>
    [Fact]
    public void DesignerStateCanDropDataFieldAtCanvasPosition()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField field = new() { Name = "Amount", DisplayName = "金额", DataType = "Decimal" };
        source.Fields.Add(field);

        state.BeginDataFieldDrag(source, field);
        state.DropDataField(state.SelectedBand!, 23, 8);

        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("[Data.Amount]", text.Expression);
        Assert.Equal(22.5, text.Left);
        Assert.Equal(7.5, text.Top);
    }

    /// <summary>验证数据源节点可直接拖到 DataBand 建立绑定，且错误 Band 不会被修改。</summary>
    [Fact]
    public async Task DesignerStateCanDragDataSourceToDataBandAndUndo()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];
        source.Name = "Orders";
        ReportBand header = state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.PageHeader);
        ReportBand dataBand = state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        dataBand.DataSourceName = null;

        state.BeginDataSourceDrag(source);
        Assert.True(state.HasPendingPaletteItem);
        state.DropPaletteItem(header, 5, 5);
        Assert.Null(header.DataSourceName);
        Assert.Contains("数据 Band", state.StatusMessage, StringComparison.Ordinal);
        Assert.False(state.HasPendingPaletteItem);

        state.BeginDataSourceDrag(source);
        state.DropPaletteItem(dataBand, 15, 10);
        Assert.Equal("Orders", dataBand.DataSourceName);
        Assert.Equal(dataBand, state.SelectedBand);
        Assert.False(state.HasPendingPaletteItem);

        await state.UndoAsync();
        ReportBand restored = state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        Assert.Null(restored.DataSourceName);
    }

    /// <summary>验证禁用的数据源或字段不会残留待拖状态，也不会意外生成组件。</summary>
    [Fact]
    public void DesignerStateRejectsDisabledDictionaryItems()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField field = new() { Name = "Secret", Enabled = false };
        source.Fields.Add(field);

        state.BeginDataFieldDrag(source, field);
        Assert.False(state.HasPendingPaletteItem);
        Assert.Contains("已禁用", state.StatusMessage, StringComparison.Ordinal);

        source.Enabled = false;
        state.BeginDataSourceDrag(source);
        Assert.False(state.HasPendingPaletteItem);
        Assert.Contains("已禁用", state.StatusMessage, StringComparison.Ordinal);
    }


    /// <summary>验证工具箱中的全部常用组件都可拖放到目标 Band，而不是只能点击添加。</summary>
    [Fact]
    public void DesignerStateCanDropEveryComponentTool()
    {
        foreach (DesignerToolKind tool in Enum.GetValues<DesignerToolKind>())
        {
            DesignerState state = new();
            int before = state.SelectedBand!.Components.Count;

            state.BeginComponentToolDrag(tool);
            state.DropPaletteItem(state.SelectedBand, 30, 5);

            Assert.Equal(before + 1, state.SelectedBand.Components.Count);
            Assert.NotNull(state.SelectedComponent);
            Assert.Equal(30, state.SelectedComponent.Left);
            Assert.True(state.HasUnsavedChanges);
        }
    }

    /// <summary>验证邮编工具创建独立模型，并继承 FastReport 默认的六段、格框和识别标记。</summary>
    [Fact]
    public void DesignerStateAddsZipCodeWithFastReportDefaults()
    {
        DesignerState state = new();

        state.BeginComponentToolDrag(DesignerToolKind.ZipCode);
        state.DropPaletteItem(state.SelectedBand!, 27.5, 8.5);

        ZipCodeObject zipCode = Assert.IsType<ZipCodeObject>(state.SelectedComponent);
        Assert.Equal(6, zipCode.SegmentCount);
        Assert.Equal(5, zipCode.SegmentWidth);
        Assert.Equal(10, zipCode.SegmentHeight);
        Assert.Equal(9, zipCode.Spacing);
        Assert.True(zipCode.ShowGrid);
        Assert.True(zipCode.ShowMarkers);
        Assert.Equal(27.5, zipCode.Left);
    }

    /// <summary>验证全部常用工具都能按 Band 内拖绘矩形创建，并以单个撤销步骤恢复。</summary>
    [Fact]
    public async Task DesignerStateCanDrawEveryComponentToolWithCustomBoundsAndUndo()
    {
        foreach (DesignerToolKind tool in Enum.GetValues<DesignerToolKind>())
        {
            DesignerState state = new();
            ReportBand band = state.SelectedBand!;
            band.Height = 50;
            int before = band.Components.Count;

            state.BeginComponentToolDrag(tool);
            state.DrawPaletteItem(band, 13.1, 6.2, 36.1, 12.1);

            Assert.Equal(before + 1, band.Components.Count);
            Assert.NotNull(state.SelectedComponent);
            Assert.Equal(12.5, state.SelectedComponent.Left);
            Assert.Equal(5, state.SelectedComponent.Top);
            Assert.Equal(35, state.SelectedComponent.Width);
            Assert.Equal(12.5, state.SelectedComponent.Height);
            Assert.False(state.HasPendingPaletteItem);

            await state.UndoAsync();
            Assert.Equal(before, state.SelectedBand!.Components.Count);
        }
    }

    /// <summary>验证数据字段也可使用拖绘尺寸，并保持位置和尺寸的网格吸附。</summary>
    [Fact]
    public void DesignerStateCanDrawDataFieldWithCustomBounds()
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        band.Height = 50;
        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField field = new() { Name = "Amount", DisplayName = "金额", DataType = "Decimal" };
        source.Fields.Add(field);

        state.BeginDataFieldDrag(source, field);
        state.DrawPaletteItem(band, 23.1, 8.1, 52.1, 11.1);

        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("[Data.Amount]", text.Expression);
        Assert.Equal(22.5, text.Left);
        Assert.Equal(7.5, text.Top);
        Assert.Equal(52.5, text.Width);
        Assert.Equal(10, text.Height);
        Assert.False(state.HasPendingPaletteItem);
    }


    /// <summary>验证取消的工具箱拖放不会在下一次普通画布点击时误创建组件。</summary>
    [Fact]
    public void DesignerStateCancelsStaleComponentToolDrag()
    {
        DesignerState state = new();
        int before = state.SelectedBand!.Components.Count;
        state.BeginComponentToolDrag(DesignerToolKind.Text);

        state.CancelPaletteDrag();
        state.DropPaletteItem(state.SelectedBand, 20, 5);

        Assert.Equal(before, state.SelectedBand.Components.Count);
    }

    /// <summary>验证批量字段放置按 Band 可用高度自动换列，并共享一次撤销快照。</summary>
    [Fact]
    public async Task DesignerStateCanBatchPlaceDataFieldsAndUndo()
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        band.Components.Clear();
        band.Height = 28;
        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField[] fields = Enumerable.Range(1, 5).Select(index => new ReportDataField { Name = $"Field{index}", DisplayName = $"字段 {index}" }).ToArray();
        source.Fields.AddRange(fields);
        int originalCount = band.Components.Count;

        state.AddDataFieldsText(source, fields, 5, 5);

        TextObject[] created = band.Components.Cast<TextObject>().ToArray();
        Assert.Equal(5, created.Length);
        Assert.Equal((5d, 5d), (created[0].Left, created[0].Top));
        Assert.Equal((5d, 15d), (created[1].Left, created[1].Top));
        Assert.Equal((55d, 5d), (created[2].Left, created[2].Top));
        Assert.Equal(5, state.SelectedComponents.Count);
        Assert.Equal("[Data.Field5]", Assert.IsType<TextObject>(state.SelectedComponent).Expression);

        await state.UndoAsync();
        Assert.Equal(originalCount, state.Report.Pages[0].Bands[0].Components.Count);
    }

    /// <summary>验证标签/值模板生成左右配对组件、按高度换列，并保持整批选择。</summary>
    [Fact]
    public void DesignerStateCanCreateLabelValueFieldLayout()
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        band.Components.Clear();
        band.Height = 28;
        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField[] fields =
        [
            new() { Name = "Code", DisplayName = "编码" },
            new() { Name = "Name", DisplayName = "名称" },
            new() { Name = "Amount", DisplayName = "金额" },
        ];

        source.Fields.AddRange(fields);
        state.AddDataFieldsLayout(fields.Select(field => (source, field)), DesignerDataFieldLayoutKind.LabelValue, 5, 5);

        TextObject[] created = band.Components.Cast<TextObject>().ToArray();
        Assert.Equal(6, created.Length);
        Assert.Equal(("编码：", 5d, 5d, 28d), (created[0].Text, created[0].Left, created[0].Top, created[0].Width));
        Assert.Equal("[Data.Code]", created[1].Expression);
        Assert.Equal(("名称：", 5d, 15d), (created[2].Text, created[2].Left, created[2].Top));
        Assert.Equal(("金额：", 92d, 5d), (created[4].Text, created[4].Left, created[4].Top));
        Assert.Equal(6, state.SelectedComponents.Count);
        Assert.Contains("标签/值", state.StatusMessage, StringComparison.Ordinal);
    }

    /// <summary>验证原生表格模板创建表头和明细表达式，并自动绑定单一数据源。</summary>
    [Fact]
    public async Task DesignerStateCanCreateNativeTableFromDataFieldsAndUndo()
    {
        DesignerState state = new();
        ReportBand band = state.Report.Pages[0].Bands.First(item => item.Kind == ReportBandKind.Data);
        state.SelectBand(band);
        band.Components.Clear();
        band.DataSourceName = null;
        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField[] fields = [new() { Name = "Code", DisplayName = "编码" }, new() { Name = "Amount", DisplayName = "金额" }];

        source.Fields.AddRange(fields);
        state.AddDataFieldsLayout(fields.Select(field => (source, field)), DesignerDataFieldLayoutKind.Table);

        TableObject table = Assert.IsType<TableObject>(Assert.Single(band.Components));
        Assert.True(table.RepeatHeader);
        Assert.Equal(2, table.Columns.Count);
        Assert.Equal("编码", table.Rows[0].Cells[0].Text);
        Assert.True(table.Rows[0].Cells[0].Bold);
        Assert.Equal("[Data.Amount]", table.Rows[1].Cells[1].Expression);
        Assert.Equal(source.Name, band.DataSourceName);
        Assert.Same(table, state.SelectedComponent);

        await state.UndoAsync();
        ReportBand restored = state.Report.Pages[0].Bands.First(item => item.Kind == ReportBandKind.Data);
        Assert.Empty(restored.Components);
        Assert.Null(restored.DataSourceName);
    }

    /// <summary>空数据带批量放入多表字段时不能猜测行源，作者须先明确绑定。</summary>
    [Fact]
    public void DesignerStateRejectsMultipleSourcesInOneDataBand()
    {
        DesignerState state = new();
        ReportBand band = state.Report.Pages[0].Bands.First(item => item.Kind == ReportBandKind.Data);
        state.SelectBand(band);
        band.Components.Clear();
        band.DataSourceName = null;
        ReportDataSource first = state.Report.DataSources[0];
        ReportDataSource second = new() { Name = "Other" };
        state.Report.DataSources.Add(second);
        ReportDataField firstField = new() { Name = "Code" };
        ReportDataField secondField = new() { Name = "Title" };
        first.Fields.Add(firstField);
        second.Fields.Add(secondField);

        state.AddDataFieldsLayout([(first, firstField), (second, secondField)], DesignerDataFieldLayoutKind.Table);

        Assert.Empty(band.Components);
        Assert.Null(band.DataSourceName);
        Assert.Empty(state.SelectedComponents);
        Assert.Contains("一个数据源", state.ErrorMessage);
    }
    /// <summary>验证数据连接可由设计器维护，删除时清理数据源引用，并支持单步撤销。</summary>
    [Fact]
    public async Task DesignerStateManagesDataConnectionsAndReferences()
    {
        DesignerState state = new();
        state.AddDataConnection();
        ReportDataConnection connection = Assert.Single(state.Report.DataConnections);
        state.UpdateDataConnection(connection, item => { item.Name = "MainDb"; item.Provider = "SQLiteDataConnection"; item.ConnectionString = "Data Source=test.db"; });
        ReportDataSource source = state.Report.DataSources[0];
        state.UpdateDataSourceConnection(source, "MainDb");
        state.UpdateDataSourceTableName(source, "Orders");
        Assert.Equal("MainDb", source.ConnectionName);
        Assert.Equal("Orders", source.TableName);

        state.RemoveDataConnection(connection);
        Assert.Empty(state.Report.DataConnections);
        Assert.Null(source.ConnectionName);
        await state.UndoAsync();
        Assert.Single(state.Report.DataConnections);
        Assert.Equal("MainDb", state.Report.DataSources[0].ConnectionName);
    }
    /// <summary>验证工具和字段拖动期间会公开待放置状态，完成或取消后及时清理。</summary>
    [Fact]
    public void DesignerStateTracksPendingPaletteItem()
    {
        DesignerState state = new();
        Assert.False(state.HasPendingPaletteItem);

        state.BeginComponentToolDrag(DesignerToolKind.Text);
        Assert.True(state.HasPendingPaletteItem);
        state.CancelPaletteDrag();
        Assert.False(state.HasPendingPaletteItem);
    }

    /// <summary>验证 Band 高度拖动遵循网格吸附和最小高度，并且可撤销。</summary>
    [Fact]
    public async Task DesignerStateCanPreviewAndUndoBandHeight()
    {
        DesignerState state = new();
        ReportBand band = state.SelectedBand!;
        double originalHeight = band.Height;
        state.CaptureEditSnapshot();

        state.PreviewBandHeight(band, 23.2);
        Assert.Equal(22.5, band.Height);
        state.PreviewBandHeight(band, 1);
        Assert.Equal(4, band.Height);

        await state.UndoAsync();
        Assert.Equal(originalHeight, state.Report.Pages[0].Bands[0].Height);
    }
    /// <summary>验证本地工作区配置会修正异常宽度并清理无效字段树节点。</summary>
    [Fact]
    public void DesignerWorkspaceLayoutNormalizesPersistedValues()
    {
        DesignerWorkspaceLayout layout = new()
        {
            PaletteWidth = double.NaN,
            InspectorWidth = 900,
            ExpandedDataSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Orders", "", "orders" },
        };

        layout.Normalize();

        Assert.Equal(250, layout.PaletteWidth);
        Assert.Equal(520, layout.InspectorWidth);
        Assert.Single(layout.ExpandedDataSources);
        Assert.Contains("ORDERS", layout.ExpandedDataSources);
    }

    /// <summary>验证字段树展开状态按数据源名称切换且忽略名称大小写。</summary>
    [Fact]
    public void DesignerWorkspaceLayoutTogglesDataSourceExpansion()
    {
        DesignerWorkspaceLayout layout = new();

        Assert.True(layout.ToggleDataSource("Orders"));
        Assert.Contains("orders", layout.ExpandedDataSources);
        Assert.False(layout.ToggleDataSource("ORDERS"));
        Assert.Empty(layout.ExpandedDataSources);
    }
    private static ReportDocument CreateInlineSubreport(string text)
    {
        ReportDocument report = new()
        {
            Name = "内联子报表",
        };

        ReportPage page = new()
        {
            Name = "SubPage1",
        };

        page.Bands.Add(new ReportBand
        {
            Name = "SubData1",
            Kind = ReportBandKind.Data,
            Height = 18,
            Components =
            [
                new TextObject
                {
                    Name = "SubText1",
                    Text = text,
                    Left = 2,
                    Top = 2,
                    Width = 60,
                    Height = 8,
                },
            ],
        });

        report.Pages.Add(page);
        return report;
    }

    private static ReportDocument CreateReportWithSubreportReference(string templateReference)
    {
        ReportDocument report = new()
        {
            Name = "主报表",
        };

        ReportPage page = new()
        {
            Name = "Page1",
        };

        page.Bands.Add(new ReportBand
        {
            Name = "Data1",
            Kind = ReportBandKind.Data,
            Height = 30,
            Components =
            [
                new SubreportObject
                {
                    Name = "Subreport1",
                    TemplateReference = templateReference,
                    Left = 4,
                    Top = 4,
                    Width = 80,
                    Height = 20,
                },
            ],
        });

        report.Pages.Add(page);
        return report;
    }
    /// <summary>
    /// 验证 Ribbon 点击添加的大尺寸组件会被限制在当前 Band 内，不覆盖相邻 Band。
    /// </summary>
    [Fact]
    public void DesignerStateKeepsDirectlyAddedComponentsInsideSelectedBand()
    {
        DesignerState state = new();
        Assert.NotNull(state.SelectedBand);
        ReportBand band = state.SelectedBand!;
        band.Height = 18;

        state.AddPicture();

        PictureObject picture = Assert.IsType<PictureObject>(Assert.Single(band.Components));
        Assert.True(picture.Top >= 0);
        Assert.True(picture.Height <= band.Height);
        Assert.True(picture.Top + picture.Height <= band.Height);
        Assert.Same(picture, state.SelectedComponent);
        Assert.Contains(picture, state.SelectedComponents);
    }

    /// <summary>验证页面新增、排序、删除和撤销保持选择与模板结构一致。</summary>
    [Fact]
    public async Task DesignerStateCanEditPageStructureWithUndo()
    {
        DesignerState state = new();
        ReportPage first = state.SelectedPage!;

        state.AddPage();
        ReportPage second = state.SelectedPage!;
        Assert.Equal("Page2", second.Name);
        Assert.Equal(2, state.Report.Pages.Count);
        Assert.True(state.CanMoveSelectedPageBackward);

        Assert.True(state.MoveSelectedPage(-1));
        Assert.Same(second, state.Report.Pages[0]);
        Assert.True(state.DeleteSelectedPage());
        Assert.Single(state.Report.Pages);
        Assert.Same(first, state.SelectedPage);

        await state.UndoAsync();
        Assert.Equal(2, state.Report.Pages.Count);
        Assert.Equal("Page2", state.Report.Pages[0].Name);
    }

    /// <summary>验证新增 Band 按商业报表常用顺序放置，名称全报表唯一且可调整层次。</summary>
    [Fact]
    public void DesignerStateCanAddAndReorderBands()
    {
        DesignerState state = new();
        ReportPage page = state.SelectedPage!;

        ReportBand title = state.AddBand(ReportBandKind.ReportTitle)!;
        ReportBand groupHeader = state.AddBand(ReportBandKind.GroupHeader)!;
        ReportBand summary = state.AddBand(ReportBandKind.ReportSummary)!;

        Assert.Equal(ReportBandKind.ReportTitle, page.Bands[0].Kind);
        Assert.True(page.Bands.IndexOf(groupHeader) < page.Bands.FindIndex(band => band.Kind == ReportBandKind.Data));
        Assert.True(page.Bands.IndexOf(summary) < page.Bands.FindIndex(band => band.Kind == ReportBandKind.PageFooter));
        Assert.Equal(page.Bands.Count, page.Bands.Select(band => band.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        state.SelectBand(groupHeader);
        int before = page.Bands.IndexOf(groupHeader);
        Assert.True(state.MoveSelectedBand(1));
        Assert.Equal(before + 1, page.Bands.IndexOf(groupHeader));
        state.ChangeSelectedBandKind(ReportBandKind.GroupFooter);
        Assert.Equal(ReportBandKind.GroupFooter, groupHeader.Kind);
        Assert.Same(title, page.Bands[0]);
    }

    /// <summary>验证删除含组件的 Band 会安全迁移选择，并可通过一次撤销完整恢复。</summary>
    [Fact]
    public async Task DesignerStateCanDeleteBandAndRestoreItWithUndo()
    {
        DesignerState state = new();
        ReportBand data = state.SelectedPage!.Bands.Single(band => band.Kind == ReportBandKind.Data);
        state.SelectBand(data);
        state.AddText();
        string bandName = data.Name;

        Assert.True(state.DeleteSelectedBand());
        Assert.DoesNotContain(state.SelectedPage!.Bands, band => band.Name == bandName);
        Assert.Null(state.SelectedComponent);
        Assert.Empty(state.SelectedComponents);

        await state.UndoAsync();
        Assert.Contains(state.SelectedPage!.Bands, band => band.Name == bandName && band.Components.Count == 1);
    }

    /// <summary>验证功能区字体命令可批量修改混合组件，并保留统一选择状态。</summary>
    [Fact]
    public void DesignerStateCanApplyRibbonAppearanceToMultipleComponents()
    {
        DesignerState state = new();
        state.AddText();
        state.AddPicture();
        state.SelectAllComponentsInSelectedBand();

        state.SetSelectedFontFamily("Microsoft YaHei");
        state.SetSelectedFontSize(14);
        state.SetSelectedForeground("#123456");
        state.SetSelectedBackground("#fedcba");
        state.ToggleSelectedBold();
        state.ToggleSelectedItalic();

        Assert.Equal(2, state.SelectedComponents.Count);
        Assert.All(state.SelectedComponents, component =>
        {
            Assert.Equal("Microsoft YaHei", component.FontFamily);
            Assert.Equal(14, component.FontSize);
            Assert.Equal("#123456", component.Foreground);
            Assert.Equal("#fedcba", component.Background);
            Assert.True(component.Bold);
            Assert.True(component.Italic);
        });
    }

    /// <summary>验证文本对齐命令只修改多选中的文本对象，并可通过一次撤销恢复。</summary>
    [Fact]
    public async Task DesignerStateCanAlignSelectedTextObjectsAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        state.AddPicture();
        state.SelectAllComponentsInSelectedBand();
        Assert.Equal(1, state.SelectedTextObjectCount);

        state.SetSelectedTextHorizontalAlignment(TextHorizontalAlignment.Right);

        Assert.Equal(TextHorizontalAlignment.Right, text.HorizontalAlignment);
        await state.UndoAsync();
        TextObject restored = Assert.IsType<TextObject>(state.SelectedBand!.Components.Single(component => component is TextObject));
        Assert.Equal(TextHorizontalAlignment.Left, restored.HorizontalAlignment);
    }

    /// <summary>验证工作区预设正确控制面板状态，并在交换停靠后保留用户上下文。</summary>
    [Fact]
    public void DesignerWorkspaceLayoutAppliesPresetsAndPreservesDockContext()
    {
        DesignerWorkspaceLayout layout = new()
        {
            PanelsSwapped = true,
            ExpandedDataSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Orders" },
        };

        layout.ApplyPreset(DesignerWorkspacePreset.CanvasFocused);
        Assert.True(layout.PaletteCollapsed);
        Assert.True(layout.InspectorCollapsed);
        Assert.True(layout.PanelsSwapped);
        Assert.Contains("Orders", layout.ExpandedDataSources);

        layout.ApplyPreset(DesignerWorkspacePreset.InspectorFocused);
        Assert.True(layout.PaletteCollapsed);
        Assert.False(layout.InspectorCollapsed);
        Assert.Equal(420, layout.InspectorWidth);
        Assert.Equal(DesignerWorkspacePreset.InspectorFocused, layout.Preset);

        layout.ApplyPreset(DesignerWorkspacePreset.Default);
        Assert.False(layout.PaletteCollapsed);
        Assert.False(layout.InspectorCollapsed);
        Assert.Equal(250, layout.PaletteWidth);
        Assert.Equal(320, layout.InspectorWidth);
    }

    /// <summary>验证指针进入画布右下热区时按距离渐进滚动。</summary>
    [Fact]
    public void DesignerAutoScrollMovesTowardPointerNearViewportEdge()
    {
        DesignerScrollViewport viewport = new(100, 50, 800, 600, 200, 300, 1600, 1800);

        DesignerScrollDelta delta = DesignerAutoScrollEngine.Calculate(895, 645, viewport);

        Assert.InRange(delta.Left, 20, 24);
        Assert.InRange(delta.Top, 20, 24);
    }

    /// <summary>验证画布到达内容边界时不会累计无法执行的自动滚屏位移。</summary>
    [Fact]
    public void DesignerAutoScrollStopsAtContentBoundary()
    {
        DesignerScrollViewport viewport = new(0, 0, 500, 400, 0, 600, 1000, 1000);

        DesignerScrollDelta delta = DesignerAutoScrollEngine.Calculate(2, 398, viewport);

        Assert.Equal(0, delta.Left);
        Assert.Equal(0, delta.Top);
    }

    /// <summary>验证画布中央和无效配置均不触发自动滚屏。</summary>
    [Fact]
    public void DesignerAutoScrollIgnoresSafeAreaAndInvalidConfiguration()
    {
        DesignerScrollViewport viewport = new(10, 20, 700, 500, 100, 100, 1400, 1000);

        Assert.Equal(default, DesignerAutoScrollEngine.Calculate(350, 260, viewport));
        Assert.Equal(default, DesignerAutoScrollEngine.Calculate(705, 515, viewport, edgeSize: 0));
    }
    /// <summary>验证多选中的任意对象都可提升为主对象，并保持选择集合不丢失。</summary>
    [Fact]
    public void DesignerStateCanPromotePrimarySelectedComponent()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.SetPrimarySelectedComponent(first);

        Assert.Equal(first, state.SelectedComponent);
        Assert.Equal(2, state.SelectedComponents.Count);
        Assert.Equal(first, state.SelectedComponents[^1]);
        Assert.Contains(second, state.SelectedComponents);
    }

    /// <summary>验证切换主对象后，对齐和等尺寸命令统一采用新的主对象作为基准。</summary>
    [Fact]
    public void DesignerStateBulkArrangeUsesPromotedPrimaryComponent()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.UpdateComponentBounds(first, 12, 4, 30, 8);
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.UpdateComponentBounds(second, 60, 14, 55, 20);
        state.SelectComponent(first);
        state.SelectComponent(second, true);
        state.SetPrimarySelectedComponent(first);

        state.AlignSelectedComponents(ComponentAlignment.Left);
        state.MatchSelectedComponentSize(ComponentSizeMatch.Both);

        Assert.Equal(first.Left, second.Left);
        Assert.Equal(first.Width, second.Width);
        Assert.Equal(first.Height, second.Height);
        Assert.Equal(first, state.SelectedComponent);
    }
    /// <summary>验证缩放预览先完成网格和边界规范化，尺寸浮层可直接读取最终四项数值。</summary>
    [Fact]
    public void DesignerResizePreviewExposesNormalizedBoundsForMeasurementHud()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent component = state.SelectedComponent!;

        state.PreviewComponentBounds(component, 13.2, 2.7, 52.1, 11.9);

        Assert.Equal(12.5, component.Left);
        Assert.Equal(2.5, component.Top);
        Assert.Equal(52.5, component.Width);
        Assert.Equal(12.5, component.Height);
    }
    /// <summary>验证键盘缩放批量修改未锁定对象，并通过一次撤销恢复整批尺寸。</summary>
    [Fact]
    public async Task DesignerStateKeyboardResizeUpdatesSelectionAndUndo()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);
        double firstWidth = first.Width;
        double firstHeight = first.Height;
        double secondWidth = second.Width;
        double secondHeight = second.Height;

        state.ResizeSelectedComponents(1, -1);

        Assert.Equal(firstWidth + 1, first.Width);
        Assert.Equal(firstHeight - 1, first.Height);
        Assert.Equal(secondWidth + 1, second.Width);
        Assert.Equal(secondHeight - 1, second.Height);
        await state.UndoAsync();
        Assert.Equal(firstWidth, state.SelectedBand!.Components[0].Width);
        Assert.Equal(secondWidth, state.SelectedBand.Components[1].Width);
    }

    /// <summary>验证设计器可批量设置 GrowToBottom，并以单个撤销步骤恢复全部组件。</summary>
    [Fact]
    public async Task DesignerStateCanBatchUpdateGrowToBottomAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddShape();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.UpdateSelectedCommonProperties(growToBottom: true);

        Assert.All(state.SelectedComponents, component => Assert.True(component.GrowToBottom));
        await state.UndoAsync();
        Assert.All(state.SelectedComponents, component => Assert.False(component.GrowToBottom));
    }

    /// <summary>验证设计器可批量设置 ShiftMode，并通过一个撤销节点恢复默认 Always。</summary>
    [Fact]
    public async Task DesignerStateCanBatchUpdateShiftModeAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.UpdateSelectedCommonProperties(shiftMode: ReportComponentShiftMode.WhenOverlapped);

        Assert.All(state.SelectedComponents, component => Assert.Equal(ReportComponentShiftMode.WhenOverlapped, component.ShiftMode));
        await state.UndoAsync();
        Assert.All(state.SelectedComponents, component => Assert.Equal(ReportComponentShiftMode.Always, component.ShiftMode));
    }

    /// <summary>验证设计器可批量切换 Anchor 边缘和 Dock，并逐步撤销到默认 Left/Top 与 None。</summary>
    [Fact]
    public async Task DesignerStateCanBatchUpdateAnchorDockAndUndo()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddShape();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);
        state.SelectComponent(second, true);

        state.UpdateSelectedAnchor(ReportAnchorStyles.Right, true);
        state.UpdateSelectedAnchor(ReportAnchorStyles.Top, false);
        state.UpdateSelectedCommonProperties(dock: ReportDockStyle.Fill);

        Assert.All(state.SelectedComponents, component =>
        {
            Assert.Equal(ReportAnchorStyles.Left | ReportAnchorStyles.Right, component.Anchor);
            Assert.Equal(ReportDockStyle.Fill, component.Dock);
        });
        await state.UndoAsync();
        Assert.All(state.SelectedComponents, component => Assert.Equal(ReportDockStyle.None, component.Dock));
        await state.UndoAsync();
        Assert.All(state.SelectedComponents, component => Assert.True(component.Anchor.HasFlag(ReportAnchorStyles.Top)));
        await state.UndoAsync();
        Assert.All(state.SelectedComponents, component => Assert.Equal(ReportAnchorStyles.Left | ReportAnchorStyles.Top, component.Anchor));
    }

    /// <summary>验证方向键空间导航优先选择指定方向上综合距离最近的对象。</summary>
    [Fact]
    public void DesignerStateCanNavigateComponentsBySpatialDirection()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        state.AddText();
        ReportComponent origin = state.SelectedComponent!;
        state.UpdateComponentBounds(origin, 10, 5, 20, 6);
        state.AddPicture();
        ReportComponent right = state.SelectedComponent!;
        state.UpdateComponentBounds(right, 45, 6, 20, 6);
        state.AddShape();
        ReportComponent down = state.SelectedComponent!;
        state.UpdateComponentBounds(down, 12, 14, 20, 4);
        state.SelectComponent(origin);

        state.SelectComponentInDirection(ComponentNavigationDirection.Right);
        Assert.Equal(right, state.SelectedComponent);
        state.SelectComponent(origin);
        state.SelectComponentInDirection(ComponentNavigationDirection.Down);
        Assert.Equal(down, state.SelectedComponent);
    }

    /// <summary>验证 Tab 层级导航可循环，并支持 Shift+Tab 的反向顺序。</summary>
    [Fact]
    public void DesignerStateCanCycleComponentsByLayerOrder()
    {
        DesignerState state = new();
        state.AddText();
        ReportComponent first = state.SelectedComponent!;
        state.AddPicture();
        ReportComponent second = state.SelectedComponent!;
        state.SelectComponent(first);

        state.SelectNextComponent();
        Assert.Equal(second, state.SelectedComponent);
        state.SelectNextComponent();
        Assert.Equal(first, state.SelectedComponent);
        state.SelectNextComponent(reverse: true);
        Assert.Equal(second, state.SelectedComponent);
    }

    /// <summary>验证修改数据源内部名称时同步 Band、组件和关系引用，而 Alias 等显示元数据不会改变引用。</summary>
    [Fact]
    public void DesignerDataSourceRenameCascadesStableReferences()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];
        string oldName = source.Name;
        ReportBand band = state.Report.Pages[0].Bands[0];
        band.DataSourceName = oldName;
        ChartObject chart = new() { Name = "Chart1", DataSourceName = oldName, Series = [new ChartSeriesDefinition { Name = "系列", DataSourceName = oldName }] };
        MatrixObject matrix = new() { Name = "Matrix1", DataSourceName = oldName };
        SubreportObject subreport = new() { Name = "Subreport1", DataSourceName = oldName };
        band.Components.AddRange([chart, matrix, subreport]);
        ReportDataRelation relation = new() { Name = "Self", ParentDataSourceName = oldName, ChildDataSourceName = oldName };
        state.Report.DataRelations.Add(relation);

        state.UpdateDataSourceName(source, "OrdersTable");
        state.UpdateDataSourceMetadata(source, item => { item.Alias = "订单"; item.Enabled = false; item.ReferenceName = "Host.Orders"; });

        Assert.Equal("OrdersTable", band.DataSourceName);
        Assert.Equal("OrdersTable", chart.DataSourceName);
        Assert.Equal("OrdersTable", chart.Series[0].DataSourceName);
        Assert.Equal("OrdersTable", matrix.DataSourceName);
        Assert.Equal("OrdersTable", subreport.DataSourceName);
        Assert.Equal("OrdersTable", relation.ParentDataSourceName);
        Assert.Equal("OrdersTable", relation.ChildDataSourceName);
        Assert.Equal("订单", source.Alias);
        Assert.False(source.Enabled);
        Assert.Equal("Host.Orders", source.ReferenceName);
    }

    /// <summary>验证容器直接子对象可被选择、拖动、八向缩放、限制在父容器内并作为单事务撤销。</summary>
    [Fact]
    public async Task DesignerStateCanMoveContainerChildWithinParentAndUndo()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand band = state.Report.Pages[0].Bands[0];
        TextObject child = new() { Name = "ChildText", Left = 4, Top = 3, Width = 10, Height = 5 };
        ShapeObject sibling = new() { Name = "ChildShape", Left = 1, Top = 1, Width = 5, Height = 4 };
        ContainerObject container = new() { Name = "Container1", Left = 20, Top = 8, Width = 30, Height = 20, Components = [child, sibling] };
        band.Components.Add(container);

        state.SelectComponent(child);
        Assert.Same(child, state.SelectedComponent);
        Assert.Same(band, state.SelectedBand);
        Assert.Same(container, state.FindOwningContainer(child));

        state.CaptureEditSnapshot();
        state.PreviewMoveSelectedComponents(child, 100, 100);
        Assert.Equal(20, child.Left, precision: 5);
        Assert.Equal(15, child.Top, precision: 5);
        Assert.Equal(20, container.Left, precision: 5);
        Assert.Equal(8, container.Top, precision: 5);

        await state.UndoAsync();
        ContainerObject restored = Assert.IsType<ContainerObject>(state.Report.Pages[0].Bands[0].Components.Single(component => component.Name == "Container1"));
        TextObject restoredChild = Assert.IsType<TextObject>(restored.Components.Single(component => component.Name == "ChildText"));
        Assert.Equal(4, restoredChild.Left, precision: 5);
        Assert.Equal(3, restoredChild.Top, precision: 5);
        Assert.Equal("ChildText", state.SelectedComponent?.Name);

        state.CaptureEditSnapshot();
        state.PreviewComponentResize(restoredChild, 4, 3, 10, 5, -10, -10, ComponentResizeHandle.TopLeft);
        Assert.Equal(0, restoredChild.Left, precision: 5);
        Assert.Equal(0, restoredChild.Top, precision: 5);
        Assert.Equal(14, restoredChild.Width, precision: 5);
        Assert.Equal(8, restoredChild.Height, precision: 5);
        await state.UndoAsync();

        restored = Assert.IsType<ContainerObject>(state.Report.Pages[0].Bands[0].Components.Single(component => component.Name == "Container1"));
        restoredChild = Assert.IsType<TextObject>(restored.Components.Single(component => component.Name == "ChildText"));
        state.SelectComponent(restoredChild);
        state.PreviewComponentResize(restoredChild, 4, 3, 10, 5, 100, 100, ComponentResizeHandle.BottomRight);
        Assert.Equal(4, restoredChild.Left, precision: 5);
        Assert.Equal(3, restoredChild.Top, precision: 5);
        Assert.Equal(26, restoredChild.Width, precision: 5);
        Assert.Equal(17, restoredChild.Height, precision: 5);
        state.PreviewComponentResize(restoredChild, 4, 3, 10, 5, 20, 20, ComponentResizeHandle.TopLeft);
        Assert.Equal(9, restoredChild.Left, precision: 5);
        Assert.Equal(4, restoredChild.Top, precision: 5);
        Assert.Equal(5, restoredChild.Width, precision: 5);
        Assert.Equal(4, restoredChild.Height, precision: 5);

        state.ChangeSelectedComponentLayer(ComponentLayerOperation.BringToFront);
        Assert.Same(restoredChild, restored.Components[^1]);
        await state.UndoAsync();

        restored = Assert.IsType<ContainerObject>(state.Report.Pages[0].Bands[0].Components.Single(component => component.Name == "Container1"));
        restoredChild = Assert.IsType<TextObject>(restored.Components.Single(component => component.Name == "ChildText"));
        state.SelectComponent(restoredChild);
        state.DuplicateSelectedComponents();
        Assert.Equal(3, restored.Components.Count);
        Assert.Contains(restored.Components, component => component.Name == "ChildTextCopy");
        await state.UndoAsync();

        restored = Assert.IsType<ContainerObject>(state.Report.Pages[0].Bands[0].Components.Single(component => component.Name == "Container1"));
        restoredChild = Assert.IsType<TextObject>(restored.Components.Single(component => component.Name == "ChildText"));
        state.SelectComponent(restoredChild);
        state.DeleteSelectedComponent();
        Assert.DoesNotContain(restored.Components, component => component.Name == "ChildText");
        await state.UndoAsync();
        Assert.Equal("ChildText", state.SelectedComponent?.Name);
    }

    /// <summary>验证八个缩放控制柄分别只移动对应边，未拖动的对侧边缘保持固定。</summary>
    [Theory]
    [InlineData(ComponentResizeHandle.TopLeft, 12, 11, 8, 5)]
    [InlineData(ComponentResizeHandle.Top, 10, 11, 10, 5)]
    [InlineData(ComponentResizeHandle.TopRight, 10, 11, 12, 5)]
    [InlineData(ComponentResizeHandle.Right, 10, 8, 12, 8)]
    [InlineData(ComponentResizeHandle.BottomRight, 10, 8, 12, 11)]
    [InlineData(ComponentResizeHandle.Bottom, 10, 8, 10, 11)]
    [InlineData(ComponentResizeHandle.BottomLeft, 12, 8, 8, 11)]
    [InlineData(ComponentResizeHandle.Left, 12, 8, 8, 8)]
    public void DesignerStateSupportsAllEightContainerChildResizeHandles(
        ComponentResizeHandle handle,
        double expectedLeft,
        double expectedTop,
        double expectedWidth,
        double expectedHeight)
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand band = state.Report.Pages[0].Bands[0];
        TextObject child = new() { Name = "ChildText", Left = 10, Top = 8, Width = 10, Height = 8 };
        band.Components.Add(new ContainerObject
        {
            Name = "Container1",
            Width = 40,
            Height = 30,
            Components = [child],
        });
        state.SelectComponent(child);

        state.PreviewComponentResize(child, 10, 8, 10, 8, 2, 3, handle);

        Assert.Equal(expectedLeft, child.Left, precision: 5);
        Assert.Equal(expectedTop, child.Top, precision: 5);
        Assert.Equal(expectedWidth, child.Width, precision: 5);
        Assert.Equal(expectedHeight, child.Height, precision: 5);
    }

    /// <summary>验证任意深度容器路径、Band 绝对偏移、父级导航和局部边界操作使用全部祖先坐标。</summary>
    [Fact]
    public async Task DesignerStateCanNavigateAndEditNestedContainerDescendant()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand band = state.Report.Pages[0].Bands[0];
        TextObject innerText = new() { Name = "InnerText", Left = 2, Top = 1, Width = 5, Height = 4 };
        ContainerObject inner = new() { Name = "Inner", Left = 5, Top = 4, Width = 15, Height = 10, Components = [innerText] };
        ContainerObject card = new() { Name = "Card", Left = 20, Top = 8, Width = 35, Height = 24, Components = [inner] };
        band.Components.Add(card);

        state.SelectComponent(innerText);
        Assert.Equal(["Card", "Inner", "InnerText"], state.GetComponentHierarchy(innerText).Select(component => component.Name));
        Assert.Equal((27d, 13d), state.GetComponentOffsetWithinBand(innerText));
        Assert.Same(inner, state.FindOwningContainer(innerText));

        state.SelectParentContainer(innerText);
        Assert.Same(inner, state.SelectedComponent);
        state.SelectParentContainer(inner);
        Assert.Same(card, state.SelectedComponent);

        state.SelectComponent(innerText);
        state.CaptureEditSnapshot();
        state.PreviewMoveSelectedComponents(innerText, 100, 100);
        Assert.Equal(10, innerText.Left, precision: 5);
        Assert.Equal(6, innerText.Top, precision: 5);
        Assert.Equal((35d, 18d), state.GetComponentOffsetWithinBand(innerText));

        state.PreviewComponentResize(innerText, 2, 1, 5, 4, 100, 100, ComponentResizeHandle.BottomRight);
        Assert.Equal(13, innerText.Width, precision: 5);
        Assert.Equal(9, innerText.Height, precision: 5);
        await state.UndoAsync();

        Assert.Equal("InnerText", state.SelectedComponent?.Name);
        Assert.Equal(["Card", "Inner", "InnerText"], state.GetComponentHierarchy(state.SelectedComponent!).Select(component => component.Name));
        Assert.Equal((27d, 13d), state.GetComponentOffsetWithinBand(state.SelectedComponent!));
    }

    /// <summary>验证 Ribbon、工具箱拖绘和数据字段都能直接新增到任意深度容器且保持局部坐标。</summary>
    [Fact]
    public async Task DesignerStateCanInsertToolsAndFieldsIntoNestedContainer()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand band = state.Report.Pages[0].Bands[0];
        ContainerObject inner = new() { Name = "Inner", Left = 5, Top = 4, Width = 30, Height = 20 };
        ContainerObject card = new() { Name = "Card", Left = 20, Top = 8, Width = 45, Height = 30, Components = [inner] };
        band.Components.Add(card);

        state.SelectComponent(inner);
        state.AddText();
        TextObject ribbonText = Assert.IsType<TextObject>(Assert.Single(inner.Components));
        Assert.Equal(10, ribbonText.Left, precision: 5);
        Assert.Equal(20, ribbonText.Width, precision: 5);

        state.BeginComponentToolDrag(DesignerToolKind.Shape);
        state.DrawPaletteItem(band, inner, 3, 2, 12, 6);
        ShapeObject shape = Assert.IsType<ShapeObject>(inner.Components[1]);
        Assert.Equal((3d, 2d, 12d, 6d), (shape.Left, shape.Top, shape.Width, shape.Height));

        ReportDataSource source = state.Report.DataSources[0];
        ReportDataField field = new() { Name = "Amount", DisplayName = "金额", DataType = "Decimal" };
        source.Fields.Add(field);
        state.BeginDataFieldDrag(source, field);
        state.DropPaletteItem(band, inner, 5, 10);

        TextObject fieldText = Assert.IsType<TextObject>(inner.Components[2]);
        Assert.Equal("[Data.Amount]", fieldText.Expression);
        Assert.Equal((5d, 10d, 25d, 8d), (fieldText.Left, fieldText.Top, fieldText.Width, fieldText.Height));
        Assert.Single(band.Components);
        Assert.Same(fieldText, state.SelectedComponent);

        await state.UndoAsync();
        ContainerObject restoredCard = Assert.IsType<ContainerObject>(Assert.Single(state.Report.Pages[0].Bands[0].Components));
        ContainerObject restoredInner = Assert.IsType<ContainerObject>(Assert.Single(restoredCard.Components));
        Assert.Equal(2, restoredInner.Components.Count);
        Assert.IsType<ShapeObject>(state.SelectedComponent);
    }

    /// <summary>验证容器工具可以从零创建多级结构，并立即接收后续拖入的子组件。</summary>
    [Fact]
    public void DesignerStateCanCreateNestedContainersFromPalette()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        state.SelectBand(band);

        state.BeginComponentToolDrag(DesignerToolKind.Container);
        state.DrawPaletteItem(band, 20, 5, 70, 35);
        ContainerObject outer = Assert.IsType<ContainerObject>(state.SelectedComponent);
        Assert.Equal((20d, 5d, 70d, 35d), (outer.Left, outer.Top, outer.Width, outer.Height));

        state.BeginComponentToolDrag(DesignerToolKind.Container);
        state.DrawPaletteItem(band, outer, 5, 4, 35, 20);
        ContainerObject inner = Assert.IsType<ContainerObject>(state.SelectedComponent);
        Assert.Same(inner, Assert.Single(outer.Components));

        state.BeginComponentToolDrag(DesignerToolKind.Text);
        state.DropPaletteItem(band, inner, 3, 2);
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);

        Assert.Same(text, Assert.Single(inner.Components));
        Assert.Single(band.Components);
        Assert.Same(outer, band.Components[0]);
    }

    /// <summary>验证容器局部框选只选择直接子对象，并支持反向矩形、追加选择和整组边界移动。</summary>
    [Fact]
    public void DesignerStateCanMarqueeAndMoveContainerChildren()
    {
        DesignerState state = new() { IsGridSnapEnabled = false };
        ReportBand band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        TextObject first = new() { Name = "First", Left = 5, Top = 4, Width = 10, Height = 5 };
        TextObject second = new() { Name = "Second", Left = 22, Top = 10, Width = 12, Height = 6 };
        ContainerObject nested = new()
        {
            Name = "Nested",
            Left = 40,
            Top = 5,
            Width = 20,
            Height = 15,
            Components = [new TextObject { Name = "GrandChild", Left = 1, Top = 1, Width = 5, Height = 4 }],
        };
        ContainerObject container = new() { Name = "Container", Left = 15, Top = 5, Width = 65, Height = 25, Components = [first, second, nested] };
        band.Components.Add(container);

        state.SelectComponentsInRectangle(band, container, 36, 20, -34, -18, false);
        Assert.Equal([first, second], state.SelectedComponents);
        Assert.Same(second, state.SelectedComponent);
        Assert.DoesNotContain(nested.Components[0], state.SelectedComponents);

        state.SelectComponentsInRectangle(band, container, 39, 4, 22, 17, true);
        Assert.Equal([first, second, nested], state.SelectedComponents);
        Assert.Same(nested, state.SelectedComponent);

        state.PreviewMoveSelectedComponents(nested, 50, 10);
        Assert.Equal((10d, 9d), (first.Left, first.Top));
        Assert.Equal((27d, 15d), (second.Left, second.Top));
        Assert.Equal((45d, 10d), (nested.Left, nested.Top));
        Assert.True(state.SelectedComponents.All(item => item.Left + item.Width <= container.Width && item.Top + item.Height <= container.Height));
    }
}

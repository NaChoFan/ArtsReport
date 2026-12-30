using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>以实际空白页、数据面板命令和表格编辑命令创建动态设计，不依赖 FRX 文件或供应商安装目录。</summary>
public sealed class DesignerDynamicTableTests
{
    /// <summary>验证行列明细、字典展开及选定字段合计均使用实际数据，保存后仍能重新编辑规则。</summary>
    /// <param name="mode">设计面板选择的迭代方式。</param>
    /// <param name="file">通过扩展名选择往返格式，不接触磁盘。</param>
    [Theory]
    [InlineData("Rows", "rows.artsreport.json")]
    [InlineData("Columns", "columns.artsreport.xml")]
    [InlineData("Fields", "columns.frx")]
    public async Task BlankReportCreatesEditableRecordsAndTotals(string mode, string file)
    {
        var (state, table) = BlankTable(true);
        DynamicTableDraft draft = new(state.Report, table) { Mode = mode, Total = "Units" };
        Assert.True(state.ApplyDynamicTable(draft), state.ErrorMessage);
        Assert.True(DynamicTableRules.TryRead(state.Report, out var plans));
        Assert.Equal("Data1", plans[table.Name].Source);
        Assert.Equal(mode == "Columns", plans[table.Name].ByColumn);
        Assert.Equal(mode == "Fields", plans[table.Name].FitToPage);
        string html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Contains("Aster", html);
        Assert.Contains("Birch", html);
        if (mode != "Fields") Assert.Contains("5137", html);

        string saved = await state.SaveTemplateAsync(file);
        Assert.Null(state.ErrorMessage);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(saved, file);
        Assert.Null(reopened.ErrorMessage);
        var restored = Assert.Single(reopened.Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>());
        DynamicTableDraft edit = new(reopened.Report, restored);
        Assert.Equal(mode, edit.Mode);
        Assert.True(edit.KeepGrid);
    }

    /// <summary>主从表以设计器创建的唯一关联筛选记录，主表标题与明细格分别提供正确的字段候选。</summary>
    [Fact]
    public async Task NestedTableUsesConfiguredRelation()
    {
        var (state, table) = BlankTable(true);
        state.AddDataSource();
        var source = state.Report.DataSources[1];
        state.UpdateDataSourceSource(source, """[{"Key":"Birch","Title":"North"}]""");
        state.AddDataRelation();
        state.UpdateDataRelation(Assert.Single(state.Report.DataRelations), relation =>
        {
            relation.ParentDataSourceName = source.Name;
            relation.ParentColumns = "Key";
            relation.ChildDataSourceName = "Data1";
            relation.ChildColumns = "Label";
        });
        var draft = new DynamicTableDraft(state.Report, table) { Master = source.Name, Total = "Units" };
        Assert.True(state.ApplyDynamicTable(draft), state.ErrorMessage);
        Assert.Equal(source.Name, state.GetTableCellExpressionContext(table).DataSourceName);
        state.UpdateTableCellExpression(table.Rows[0].Cells[0], "[Data2.Title]");
        state.SelectTableCell(table, table.Rows[2].Cells[0]);
        Assert.Equal("Data1", state.GetTableCellExpressionContext(table).DataSourceName);
        var html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("North", html);
        Assert.Contains("Birch", html);
        Assert.DoesNotContain("Aster", html);
    }

    /// <summary>从设计器插入字段图片、条码，重新调整重复规则后原单元格、子项与坐标保持不变。</summary>
    [Fact]
    public async Task CellObjectsCanBeCreatedWithoutImportAndSurviveRuleChanges()
    {
        var (state, table) = BlankTable(true);
        Assert.True(state.ApplyDynamicTable(new(state.Report, table)), state.ErrorMessage);
        var cell = table.Rows[1].Cells[0];
        state.SelectTableCell(table, cell);
        Assert.Equal("Data1", state.GetTableCellExpressionContext(table).DataSourceName);
        state.UpdateTableCellExpression(cell, null);
        state.InsertCellObject(table, cell, DesignerToolKind.Picture, "https://example.invalid/photo");
        Assert.Empty(cell.Components);
        state.InsertCellObject(table, cell, DesignerToolKind.Picture, "Data1.Photo");
        var picture = Assert.IsType<PictureObject>(state.SelectedCellObject);
        Assert.Equal(PictureSourceKind.DataField, picture.SourceKind);
        Assert.Equal(PictureSizeMode.Contain, picture.SizeMode);
        state.InsertCellObject(table, cell, DesignerToolKind.Barcode);
        var barcode = Assert.IsType<BarcodeObject>(state.SelectedCellObject);
        state.EditCellObject(barcode, () => barcode.Expression = "[Data1.Units]");
        state.SelectCellObject(table, cell, null);
        DynamicTableDraft edit = new(state.Report, table) { BreakField = "Label", BreakValue = "Birch" };
        Assert.True(state.ApplyDynamicTable(edit), state.ErrorMessage);
        Assert.Same(picture, cell.Components[0]);
        Assert.Same(barcode, cell.Components[1]);
        Assert.True(DynamicTableRules.TryRead(state.Report, out var plans));
        Assert.Equal("Birch", plans[table.Name].Break?.Value);
        string saved = await state.SaveTemplateAsync("labels.artsreport.json");
        Assert.Null(state.ErrorMessage);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(saved, "labels.artsreport.json");
        Assert.Null(reopened.ErrorMessage);
        var restored = Assert.Single(reopened.Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>());
        var items = restored.Rows[1].Cells[0].Components;
        Assert.Equal("Data1.Photo", Assert.IsType<PictureObject>(items[0]).Source);
        Assert.Equal("[Data1.Units]", Assert.IsType<BarcodeObject>(items[1]).Expression);
    }

    /// <summary>没有数据源时可直接生成乘积和指定序号表。生成、解除和撤销均只需要一次编辑。</summary>
    [Fact]
    public async Task BlankPageSupportsProductsAndRepeatedDesignIndices()
    {
        var (state, table) = BlankTable(false);
        DynamicTableDraft draft = new(state.Report, table) { Mode = "Product", FactorsAcross = 7, FactorsDown = 9 };
        Assert.True(state.ApplyDynamicTable(draft), state.ErrorMessage);
        string html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Contains("63", html);
        Assert.DoesNotContain("[factor", html);
        Assert.True(state.ApplyDynamicTable(draft, remove: true));
        Assert.Empty(table.ScriptEvents);
        Assert.True(string.IsNullOrEmpty(state.Report.ScriptCode));
        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal("Product", new DynamicTableDraft(state.Report, table).Mode);
        await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Empty(table.ScriptEvents);
        Assert.False(state.ApplyDynamicTable(draft));
        state.UpdateTableCellText(table.Rows[0].Cells[0], "HEADER_REPEAT");
        DynamicTableDraft indices = new(state.Report, table) { Mode = "Indices", Rows = "1,1,1", Columns = "1,2" };
        Assert.True(state.ApplyDynamicTable(indices), state.ErrorMessage);
        html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Equal(3, html.Split("HEADER_REPEAT").Length - 1);
    }

    /// <summary>非法序号、注入字符和已有手写脚本均拒绝提交，不覆盖原设计或原事件。</summary>
    [Fact]
    public void RejectsInvalidDraftAndPreservesUnrelatedScripts()
    {
        var (state, table) = BlankTable(true);
        var firstRow = table.Rows[0];
        Assert.False(state.ApplyDynamicTable(new(state.Report, table) { Mode = "Indices", Rows = "1,0" }));
        Assert.False(state.ApplyDynamicTable(new(state.Report, table) { BreakField = "Label", BreakValue = "\"; Other();" }));
        Assert.Same(firstRow, table.Rows[0]);
        Assert.Empty(table.ScriptEvents);
        Assert.True(state.ApplyDynamicTable(new(state.Report, table)), state.ErrorMessage);
        string edited = state.Report.ScriptCode + "\n// 保留我的批注";
        state.UpdateReportScriptCode(edited);
        Assert.False(state.ApplyDynamicTable(new(state.Report, table), remove: true));
        Assert.Equal(edited, state.Report.ScriptCode);
        Assert.Single(table.ScriptEvents);
    }

    /// <summary>按用户操作顺序创建零数据源文档，可选添加内嵌 JSON 源，再选中空数据带并插入表格。</summary>
    /// <param name="withData">是否通过设计器的数据面板命令添加字典及两笔记录。</param>
    /// <returns>实际设计器状态和当前被选中的新表格。</returns>
    private static (DesignerState State, TableObject Table) BlankTable(bool withData)
    {
        DesignerState state = new();
        state.NewBlankReport();
        Assert.Empty(state.Report.DataSources);
        if (withData)
        {
            state.AddDataSource();
            var source = Assert.Single(state.Report.DataSources);
            state.UpdateDataSourceSource(source, """[{"Label":"Aster","Units":1725},{"Label":"Birch","Units":3412}]""");
            foreach (string name in new[] { "Label", "Units", "Photo" })
            {
                state.AddDataField(source);
                state.UpdateDataField(source.Fields[^1], field => { field.Name = name; field.DisplayName = name; });
            }
        }
        state.SelectBand(state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data));
        state.AddTable();
        return (state, Assert.IsType<TableObject>(state.SelectedComponent));
    }
}

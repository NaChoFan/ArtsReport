using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>验证条件样式在设计器复制、改名及字段维护中的事务和引用边界。</summary>
public sealed class DesignerHighlightReferenceTests
{
    /// <summary>自身位置变量改名，文字、其他对象和字段不改；未启用总计也维护，且可单步撤销。</summary>
    [Fact]
    public async Task MatrixRenameMaintainsOwnConditionsAndUndo()
    {
        DesignerState state = new();
        MatrixObject matrix = CreateMatrix();
        state.Report.Pages[0].Bands[0].Components.Add(matrix);
        state.SelectComponent(matrix);
        string original = "M.RowIndex > 0 && M.ColumnIndex == 1 && M.AggregateValue > 2 && Other.RowIndex > 0 && MExtra.RowIndex > 0 && 'M.RowIndex' == 'M.RowIndex' && [Fields.M.RowIndex] > 0";
        matrix.Appearance!.Detail.Detail.ConditionalFormats[0].Condition = original;
        matrix.Appearance.Total = new() { Detail = new() { ConditionalFormats = [new() { Condition = "M.RowIndex == 2" }] } };
        state.UpdateComponentName(matrix, "Renamed");
        Assert.Equal(original.Replace("M.RowIndex > 0", "Renamed.RowIndex > 0").Replace("M.ColumnIndex", "Renamed.ColumnIndex").Replace("M.AggregateValue", "Renamed.AggregateValue"), matrix.Appearance.Detail.Detail.ConditionalFormats[0].Condition);
        Assert.Equal("Renamed.RowIndex == 2", matrix.Appearance.Total.Detail.ConditionalFormats[0].Condition);
        await state.UndoAsync();
        MatrixObject restored = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal("M", restored.Name);
        Assert.Equal(original, restored.Appearance!.Detail.Detail.ConditionalFormats[0].Condition);
        await state.RedoAsync();
        Assert.Equal("Renamed", state.SelectedComponent!.Name);
    }

    /// <summary>深复制后的条件绑定新矩阵，不修改原矩阵，样式也不共享可变实例。</summary>
    [Fact]
    public void MatrixDuplicateMaintainsCopiedNameAndIndependentStyle()
    {
        DesignerState state = new();
        MatrixObject matrix = CreateMatrix();
        state.Report.Pages[0].Bands[0].Components.Add(matrix);
        state.SelectComponent(matrix);
        state.DuplicateSelectedComponents();
        MatrixObject copy = Assert.IsType<MatrixObject>(state.SelectedComponent);
        Assert.Equal("MCopy", copy.Name);
        Assert.Equal("MCopy.RowIndex % 2 != 0", copy.Appearance!.Detail.Detail.ConditionalFormats[0].Condition);
        Assert.Equal("M.RowIndex % 2 != 0", matrix.Appearance!.Detail.Detail.ConditionalFormats[0].Condition);
        copy.Appearance.Detail.Detail.ConditionalFormats[0].Background = "#ffffff";
        Assert.Equal("#112233", matrix.Appearance.Detail.Detail.ConditionalFormats[0].Background);
    }

    /// <summary>普通表格条件随实际所属数据带的字段改名，不误改其他数据带。</summary>
    [Fact]
    public async Task TableConditionsFollowFieldRenameWithUndo()
    {
        DesignerState state = new();
        ReportDataSource source = state.Report.DataSources[0];
        source.Name = "Rows";
        ReportDataField field = new() { Name = "Value" };
        source.Fields.Add(field);
        ReportBand band = state.Report.Pages[0].Bands.Single(b => b.Kind == ReportBandKind.Data);
        band.DataSourceName = "Rows";
        TableObject table = new() { Name = "Conditions", Rows = [new() { Cells = [new() { ConditionalFormats = [new() { Condition = "[Fields.Value] > 2 && [Fields.ValueExtra] > 0" }] }] }] };
        band.Components.Add(table);
        state.UpdateDataFieldName(source, field, "Amount");
        Assert.Equal("[Fields.Amount] > 2 && [Fields.ValueExtra] > 0", table.Rows[0].Cells[0].ConditionalFormats[0].Condition);
        await state.UndoAsync();
        TableObject restored = state.Report.Pages[0].Bands.SelectMany(b => b.Components).OfType<TableObject>().Single(t => t.Name == "Conditions");
        Assert.Equal("[Fields.Value] > 2 && [Fields.ValueExtra] > 0", restored.Rows[0].Cells[0].ConditionalFormats[0].Condition);
    }

    /// <summary>文本条件随所属带字段改名，其他来源不修改，恢复同一个撤销事务。</summary>
    [Fact]
    public async Task TextConditionsFollowActualSourceFieldRename()
    {
        DesignerState state = new();
        var source = state.Report.DataSources[0]; source.Name = "Rows";
        ReportDataField field = new() { Name = "Value" }; source.Fields.Add(field);
        var band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data); band.DataSourceName = "Rows";
        TextObject text = new() { Name = "ConditionalText", ConditionalFormats = [new() { Condition = "[Fields.Value] > 2 && [Fields.ValueExtra] > 0" }] };
        band.Components.Add(text);
        TextObject foreign = new() { Name = "OtherText", ConditionalFormats = [new() { Condition = "[Fields.Value] > 2" }] };
        state.Report.Pages[0].Bands.Add(new() { DataSourceName = "Other", Components = [foreign] });
        state.UpdateDataFieldName(source, field, "Amount");
        Assert.Equal("[Fields.Amount] > 2 && [Fields.ValueExtra] > 0", text.ConditionalFormats[0].Condition);
        Assert.Equal("[Fields.Value] > 2", foreign.ConditionalFormats[0].Condition);
        await state.UndoAsync();
        var restored = state.Report.Pages[0].Bands.SelectMany(item => item.Components).OfType<TextObject>().Single(item => item.Name == "ConditionalText");
        Assert.Equal("[Fields.Value] > 2 && [Fields.ValueExtra] > 0", restored.ConditionalFormats[0].Condition);
    }

    /// <summary>构造仅带正文条件的独立Matrix样式原型。</summary>
    private static MatrixObject CreateMatrix() => new()
    {
        Name = "M", Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = [new() { Condition = "M.RowIndex % 2 != 0", Background = "#112233" }] } } }
    };
}

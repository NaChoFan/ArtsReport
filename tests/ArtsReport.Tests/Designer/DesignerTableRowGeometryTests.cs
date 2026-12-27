using ArtsReport.Tests.Export.Excel;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Export.Excel;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.Components;
using Microsoft.AspNetCore.Components;
using System.Reflection;

namespace ArtsReport.Tests.Designer;

/// <summary>表格行结构编辑必须同步真实外框，不能依靠浏览器伸展内容掩盖过期Height。</summary>
public sealed class DesignerTableRowGeometryTests
{
    /// <summary>插入/删除一行改变总高度，但不缩放原有行；总高度在同一编辑事务提交。</summary>
    [Fact]
    public void InsertAndRemoveKeepFrameEqualToRows()
    {
        var (state, table) = Create(); state.InsertTableRow(table, 1);
        Assert.Equal(50, table.Height); Assert.Equal(new[] { 10d, 20d, 20d }, table.Rows.Select(row => row.Height));
        state.RemoveTableRow(table, table.Rows[1]); Assert.Equal(30, table.Height);
    }

    /// <summary>改一行高度只改变该行和总高，其余行的物理高度不能被比例重分配。</summary>
    [Fact]
    public void SingleRowHeightUpdatesFrameWithoutScalingOtherRows()
    {
        var (state, table) = Create(); state.UpdateTableRowHeight(table.Rows[0], 15);
        Assert.Equal(35, table.Height); Assert.Equal(new[] { 15d, 20d }, table.Rows.Select(row => row.Height));
    }

    /// <summary>三类行编辑都是单个撤销事务，恢复的模板必须同时恢复行结构与外框。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task RowEditUndoRedoIsAtomic(int operation)
    {
        var (state, table) = Create();
        if (operation == 0) state.InsertTableRow(table, 1);
        else if (operation == 1) state.RemoveTableRow(table, table.Rows[0]);
        else state.UpdateTableRowHeight(table.Rows[0], 15);
        double height = table.Height; double[] rows = table.Rows.Select(row => row.Height).ToArray();
        Assert.Equal(10, table.Left); Assert.Equal(10, table.Top);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(30, table.Height); Assert.Equal(new[] { 10d, 20d }, table.Rows.Select(row => row.Height));
        Assert.False(state.CanUndo);
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(height, table.Height); Assert.Equal(rows, table.Rows.Select(row => row.Height));
    }

    /// <summary>无效行高不能写入模型、产生撤销记录或脏标记。</summary>
    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(-1)]
    public void InvalidHeightIsRejectedBeforeSnapshot(double height)
    {
        var (state, table) = Create(); state.UpdateTableRowHeight(table.Rows[0], height);
        Assert.NotNull(state.ErrorMessage); Assert.False(state.CanUndo); Assert.False(state.HasUnsavedChanges);
        Assert.Equal(30, table.Height); Assert.Equal(10, table.Rows[0].Height);
    }

    /// <summary>总和溢出时整次插入被拒绝，不能留下新增行或不合法外框。</summary>
    [Fact]
    public void OverflowInsertionIsAtomic()
    {
        var (state, table) = Create(); table.Rows[0].Height = double.MaxValue; table.Rows[1].Height = double.MaxValue;
        state.InsertTableRow(table, 1);
        Assert.NotNull(state.ErrorMessage); Assert.False(state.CanUndo); Assert.Equal(2, table.Rows.Count); Assert.Equal(30, table.Height);
    }

    /// <summary>嵌套容器内部行高也必须找到拥有者，不能只更新当前选中的顶层组件。</summary>
    [Fact]
    public void NestedOwnerUpdatesWithoutSelection()
    {
        var (state, table) = Create(); var band = state.Report.Pages[0].Bands[0];
        band.Components.Remove(table); ContainerObject container = new() { Name = "Parent", Components = [table] };
        band.Components.Add(container); state.SelectComponent(container);
        state.UpdateTableRowHeight(table.Rows[1], 25);
        Assert.Equal(35, table.Height); Assert.Equal(10, table.Rows[0].Height); Assert.Same(container, state.SelectedComponent);
    }

    /// <summary>跨行合并随插入扩张、删除收回，几何同步不能破坏已有合并结构。</summary>
    [Fact]
    public void SpanningCellSurvivesRowEdits()
    {
        var (state, table) = Create(); var cell = table.Rows[0].Cells[0]; cell.RowSpan = 2; table.Rows[1].Cells.Clear();
        state.InsertTableRow(table, 1); Assert.Equal(3, cell.RowSpan); Assert.Equal(50, table.Height);
        state.RemoveTableRow(table, table.Rows[1]); Assert.Equal(2, cell.RowSpan); Assert.Equal(30, table.Height);
        state.RemoveTableRow(table, table.Rows[0]);
        Assert.Same(cell, Assert.Single(table.Rows[0].Cells)); Assert.Equal(1, cell.RowSpan); Assert.Equal(20, table.Height);
        state.RemoveTableRow(table, table.Rows[0]); Assert.Single(table.Rows); Assert.Equal(20, table.Height);
    }

    /// <summary>空表由插入行或列恢复编辑结构时，默认8mm物理行和外框同时创建。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void EmptyTableRecoversMatchingFrame(bool column)
    {
        var (state, table) = Create(); table.Rows.Clear();
        if (column) state.InsertTableColumn(table, 0); else state.InsertTableRow(table, 0);
        Assert.Equal(8, Assert.Single(table.Rows).Height); Assert.Equal(8, table.Height);
    }

    /// <summary>布局和原生XLSX包使用编辑后的行结构，而不是设计器旧总高。</summary>
    [Fact]
    public async Task LayoutAndExportUseEditedRows()
    {
        var (state, table) = Create(); state.InsertTableRow(table, 1); state.UpdateTableRowHeight(table.Rows[0], 15);
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new());
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(item => item.SourceName == table.Name));
        Assert.Equal(55, component.Bounds.Height); Assert.Equal(55, Assert.IsType<TableLayoutContent>(component.Content).Rows.Sum(row => row.Height));
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
    }

    /// <summary>JSON/XML/FRX保存重开均应保留实际行高和同步后的外框，不只在内存编辑时一致。</summary>
    [Theory]
    [InlineData("rows.artsreport.json")] [InlineData("rows.artsreport.xml")] [InlineData("rows.frx")]
    public async Task EditedGeometrySurvivesTemplateRoundTrip(string fileName)
    {
        var (state, table) = Create(); state.InsertTableRow(table, 1); state.UpdateTableRowHeight(table.Rows[0], 15);
        ReportTemplateService service = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using MemoryStream saved = new(); await service.SaveAsync(saved, fileName, state.Report); saved.Position = 0;
        var loaded = await service.LoadAsync(saved, fileName);
        var actual = Assert.IsType<TableObject>(Assert.Single(loaded.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)));
        Assert.Equal(55, actual.Height, 6); Assert.Equal(new[] { 15d, 20d, 20d }, actual.Rows.Select(row => Math.Round(row.Height, 6)));
        Assert.Equal(10, actual.Left, 6); Assert.Equal(10, actual.Top, 6);
    }

    /// <summary>属性面板实际事件委托统一入口，不能绕开拥有者几何更新。</summary>
    [Fact]
    public void RowPropertyEventUpdatesOwningFrame()
    {
        var (state, table) = Create(); PropertyInspector inspector = new();
        typeof(PropertyInspector).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(inspector, state);
        typeof(PropertyInspector).GetMethod("UpdateTableRowHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(inspector, [table.Rows[0], new ChangeEventArgs { Value = "15" }]);
        Assert.Equal(35, table.Height); Assert.Equal(15, table.Rows[0].Height); Assert.True(state.CanUndo);
    }

    /// <summary>共享行的任一拥有者总高无效时，全体保持原状；不能先改正常表再拒绝异常表。</summary>
    [Fact]
    public void SharedRowValidationPrecedesEveryOwnerMutation()
    {
        var (state, table) = Create(); TableObject other = new() { Name = "Other", Height = 40,
            Rows = [table.Rows[0], new() { Height = double.MaxValue }, new() { Height = double.MaxValue }] };
        state.Report.Pages[0].Bands[0].Components.Add(other); state.UpdateTableRowHeight(table.Rows[0], 15);
        Assert.NotNull(state.ErrorMessage); Assert.Equal(30, table.Height); Assert.Equal(40, other.Height);
        Assert.Equal(10, table.Rows[0].Height); Assert.False(state.CanUndo);
    }

    private static (DesignerState State, TableObject Table) Create()
    {
        DesignerState state = new(); var band = state.Report.Pages[0].Bands[0]; band.Height = 100;
        TableObject table = new() { Name = "Rows", Left = 10, Top = 10, Width = 60, Height = 30,
            Rows = [new() { Height = 10, Cells = [new() { Text = "first" }] }, new() { Height = 20, Cells = [new() { Text = "last" }] }] };
        band.Components.Add(table); state.SelectComponent(table); return (state, table);
    }
}

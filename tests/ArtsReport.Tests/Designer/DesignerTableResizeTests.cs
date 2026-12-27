using ArtsReport.Tests.Export.Excel;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Layout;
using ArtsReport.Export.Excel;
using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Designer;

/// <summary>表格高度调整应同步真实行高，避免外框缩小而布局仍按旧行高展开。</summary>
public sealed class DesignerTableResizeTests
{
    /// <summary>真实浏览器缩小把手场景：外框14mm必须对应两行各7mm，不能继续各8mm。</summary>
    [Fact]
    public void TableHeightResizeUpdatesPhysicalRows()
    {
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.ResizeComponent(table, 110, 14);
        Assert.Equal(14, table.Height); Assert.Equal(14, table.Rows.Sum(row => row.Height), 8);
        Assert.All(table.Rows, row => Assert.Equal(7, row.Height, 8));
    }

    /// <summary>八个把手统一保持行高比例，左右把手不误改纵向结构，单事务撤销/重做恢复行与外框。</summary>
    [Theory]
    [InlineData(ComponentResizeHandle.TopLeft)] [InlineData(ComponentResizeHandle.Top)] [InlineData(ComponentResizeHandle.TopRight)]
    [InlineData(ComponentResizeHandle.Left)] [InlineData(ComponentResizeHandle.Right)]
    [InlineData(ComponentResizeHandle.BottomLeft)] [InlineData(ComponentResizeHandle.Bottom)] [InlineData(ComponentResizeHandle.BottomRight)]
    public async Task HandlesKeepRatioAndUndoWholeGeometry(ComponentResizeHandle handle)
    {
        var (state, table) = Create(); state.CaptureEditSnapshot();
        state.PreviewComponentResize(table, 10, 10, 120, 30, 5, 10, handle);
        Assert.Equal(table.Height, table.Rows.Sum(row => row.Height), 8);
        Assert.Equal(2, table.Rows[1].Height / table.Rows[0].Height, 8);
        double expected = table.Height; await state.UndoAsync();
        table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Equal(30, table.Height); Assert.Equal(new[] { 10d, 20d }, table.Rows.Select(row => row.Height));
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(expected, table.Height, 8); Assert.Equal(expected, table.Rows.Sum(row => row.Height), 8);
    }

    /// <summary>移动和只改宽度不擅自修正旧模板的过期高度，只有明确改高才重分配。</summary>
    [Fact]
    public void MoveAndWidthOnlyKeepExistingRows()
    {
        var (state, table) = Create(); table.Height = 40;
        state.UpdateComponentBounds(table, 20, 15, 110, 40);
        Assert.Equal(new[] { 10d, 20d }, table.Rows.Select(row => row.Height));
        state.ResizeSelectedComponents(5, 0); Assert.Equal(40, table.Height); Assert.Equal(30, table.Rows.Sum(row => row.Height));
        state.ResizeSelectedComponents(0, 5); Assert.Equal(45, table.Height); Assert.Equal(new[] { 15d, 30d }, table.Rows.Select(row => row.Height));
    }

    /// <summary>属性高度编辑复用同一事务，不能只改外框，且一次撤销恢复全部真实行高。</summary>
    [Fact]
    public async Task PropertyHeightUsesStateGeometry()
    {
        var (state, table) = Create(); PropertyInspector inspector = new();
        typeof(PropertyInspector).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(inspector, state);
        typeof(PropertyInspector).GetMethod("UpdateHeight", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(inspector, [new ChangeEventArgs { Value = "14" }]);
        Assert.Equal(14, table.Height); Assert.Equal(14, table.Rows.Sum(row => row.Height), 8);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Equal(new[] { 10d, 20d }, table.Rows.Select(row => row.Height));
    }

    /// <summary>连续预览使用最终总高，不累加旧比例；空白/非法权重可均分，极大有限行高不会求和溢出。</summary>
    [Theory]
    [InlineData(0, 0)] [InlineData(double.NaN, -1)] [InlineData(double.MaxValue, double.MaxValue)] [InlineData(0, 8)]
    public void RowWeightsStayFiniteAcrossRepeatedPreview(double first, double second)
    {
        var (state, table) = Create(); table.Rows[0].Height = first; table.Rows[1].Height = second;
        state.PreviewComponentBounds(table, 10, 10, 120, 20); state.PreviewComponentBounds(table, 10, 10, 120, 14);
        Assert.All(table.Rows, row => Assert.True(double.IsFinite(row.Height) && row.Height >= 0));
        Assert.Equal(14, table.Rows.Sum(row => row.Height), 8);
        if (first == 0 && second > 0) Assert.Equal(new[] { 0d, 14d }, table.Rows.Select(row => row.Height));
        else Assert.All(table.Rows, row => Assert.Equal(7, row.Height, 8));
    }

    /// <summary>新建表含被Band收敛的尺寸，行高之和均应与外框一致；布局与XLSX消费同一结构。</summary>
    [Fact]
    public async Task NewTableAndLayoutSharePhysicalHeight()
    {
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(table.Height, table.Rows.Sum(row => row.Height), 8);
        foreach (var cell in table.Rows.SelectMany(row => row.Cells)) { cell.Expression = null; cell.Text = "static"; }
        state.ResizeComponent(table, 110, 14);
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new());
        var actual = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(component => component.SourceName == table.Name));
        Assert.Equal(14, actual.Bounds.Height, 8); Assert.Equal(14, Assert.IsType<TableLayoutContent>(actual.Content).Rows.Sum(row => row.Height), 8);
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
    }

    /// <summary>锁定表格的外框和行高均不变。</summary>
    [Fact]
    public void LockedTableDoesNotResizeRows()
    {
        var (state, table) = Create(); table.IsLocked = true; state.ResizeComponent(table, 80, 14);
        state.ResizeSelectedComponents(-5, -5);
        Assert.Equal(120, table.Width); Assert.Equal(30, table.Height); Assert.Equal(new[] { 10d, 20d }, table.Rows.Select(row => row.Height));
    }

    private static (DesignerState State, TableObject Table) Create()
    {
        DesignerState state = new() { IsGridSnapEnabled = false }; var band = state.Report.Pages[0].Bands[0]; band.Height = 100;
        TableObject table = new() { Name = "ResizeTable", Left = 10, Top = 10, Width = 120, Height = 30,
            Rows = [new() { Height = 10, Cells = [new() { Text = "first" }] }, new() { Height = 20, Cells = [new() { Text = "last" }] }] };
        band.Components.Add(table); state.SelectComponent(table); return (state, table);
    }
}

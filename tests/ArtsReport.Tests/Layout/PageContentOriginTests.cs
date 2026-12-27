using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Layout;

/// <summary>新布局统一使用纸张绝对坐标；页边距只应用一次，不交给各渲染器补偿。</summary>
public sealed class PageContentOriginTests
{
    /// <summary>普通、固定及叠加带均将局部X定位到内容区，Dock使用同一原点。</summary>
    [Theory]
    [InlineData(ReportBandKind.ReportTitle)]
    [InlineData(ReportBandKind.PageHeader)]
    [InlineData(ReportBandKind.PageFooter)]
    [InlineData(ReportBandKind.Overlay)]
    public async Task BandComponentsStartAtPageContentLeft(ReportBandKind kind)
    {
        ReportDocument report = Create();
        report.Pages[0].Bands.Add(new() { Name = "Band", Kind = kind, Height = 20,
            Components = [new TextObject { Name = "Local", Text = "业务", Left = 3, Width = 20, Height = 5 },
                new TextObject { Name = "Dock", Text = "靠右", Width = 10, Height = 5, Dock = ReportDockStyle.Right }] });
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        LayoutBand band = Assert.Single(Assert.Single(layout.Pages).Bands);
        Assert.Equal(15, band.Bounds.Left);
        Assert.Equal(18, band.Components.Single(item => item.SourceName == "Local").Bounds.Left);
        Assert.Equal(175, band.Components.Single(item => item.SourceName == "Dock").Bounds.Left);
        Assert.Equal(3, report.Pages[0].Bands[0].Components[0].Left); // 模板仍为带内局部坐标。
    }

    /// <summary>分栏偏移在内容区原点上相加，不能丢失或重复加入左页边距。</summary>
    [Theory]
    [InlineData(DataBandColumnLayout.AcrossThenDown)]
    [InlineData(DataBandColumnLayout.DownThenAcross)]
    public async Task ColumnsTranslateFromContentOriginOnce(DataBandColumnLayout direction)
    {
        ReportDocument report = Create();
        report.Pages[0].Bands.Add(new() { Name = "Rows", Kind = ReportBandKind.Data, Height = direction == DataBandColumnLayout.DownThenAcross ? 200 : 10, RowCount = 2,
            ColumnCount = 2, ColumnWidth = 60, ColumnLayout = direction,
            Components = [new TextObject { Name = "Text", Left = 3, Width = 20, Height = 5, Text = "行" }] });
        LayoutBand[] bands = (await new ReportLayoutEngine().LayoutAsync(report, new())).Pages.SelectMany(page => page.Bands).ToArray();
        Assert.Equal(new double[] { 15, 75 }, bands.Select(band => band.Bounds.Left));
        Assert.Equal(new double[] { 18, 78 }, bands.Select(band => Assert.Single(band.Components).Bounds.Left));
    }

    /// <summary>横向分页首片保留对象局部偏移，续片回到物理内容区左缘而非纸边。</summary>
    [Fact]
    public async Task HorizontalTablePanelsKeepContentOrigin()
    {
        ReportDocument report = Create();
        report.Pages[0].Bands.Add(new() { Name = "TableBand", Height = 10, Components = [new TableObject
        { Name = "Table", Left = 3, Width = 240, Height = 8, HorizontalPagination = true,
            Columns = Enumerable.Range(0, 12).Select(_ => new TableColumn { Width = 20 }).ToList(),
            Rows = [new TableRow { Height = 8, Cells = Enumerable.Range(0, 12).Select(index => new TableCell { Text = "C" + index }).ToList() }] }] });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(2, layout.Pages.Count);
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        Assert.Equal(new double[] { 18, 15 }, components.Select(component => component.Bounds.Left));
        Assert.Equal(12, components.SelectMany(component => Assert.IsType<TableLayoutContent>(component.Content).Rows).Sum(row => row.Cells.Count));
    }

    private static ReportDocument Create() => new() { Pages = [new ReportPage { Settings = new()
        { Width = 200, Height = 250, LeftMargin = 15, RightMargin = 15, TopMargin = 10, BottomMargin = 10 } }] };
}

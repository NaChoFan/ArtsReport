using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>用合成 FRX 核对栏尾、带内组件和固定页脚的毫米坐标。</summary>
public sealed class FrxColumnFooterPositionTests
{
    /// <summary>栏尾默认紧随正文，只有显式贴底才对齐页脚上沿。两种定位都保留组件的局部偏移。</summary>
    /// <param name="attribute">原生栏尾定位属性，空串表示模板未声明。</param>
    /// <param name="expectedTop">从纸张上沿量起的栏尾起点，单位为毫米。</param>
    /// <returns>完成布局和位置核对的异步任务。</returns>
    [Theory]
    [InlineData("", 20d)]
    [InlineData("PrintOnBottom=\"false\"", 20d)]
    [InlineData("PrintOnBottom=\"true\"", 55d)]
    public async Task ColumnFooterFollowsBodyUnlessAnchored(string attribute, double expectedTop)
    {
        var layout = await LayoutAsync("""<DataBand Name="Rows" Height="37.8" RowCount="1"/>""", attribute);
        var page = Assert.Single(layout.Pages);
        var footer = Assert.Single(page.Bands, band => band.Kind == ReportBandKind.ColumnFooter);
        Assert.Equal(expectedTop, footer.Bounds.Top, 4);
        Assert.Equal(expectedTop + 2.5, Assert.Single(footer.Components).Bounds.Top, 4);
        Assert.Equal(65, Assert.Single(page.Bands, band => band.Kind == ReportBandKind.PageFooter).Bounds.Top, 4);
    }

    /// <summary>长纸上的大栏尾保留分配高度，其位置只随实际明细行数变化，不受纸张下方空白影响。</summary>
    /// <param name="paperHeight">长纸高度，单位毫米。</param>
    /// <param name="rows">标题下方的合成行数，每行十毫米。</param>
    /// <param name="expectedTop">预期栏尾起点，单位毫米。</param>
    /// <returns>完成长纸定位核对的任务。</returns>
    [Theory]
    [InlineData(350, 1, 65)]
    [InlineData(350, 3, 85)]
    [InlineData(1000, 3, 85)]
    public async Task TallPaperKeepsSubtotalWithRows(int paperHeight, int rows, double expectedTop)
    {
        var layout = await LayoutAsync($"""
            <ReportTitleBand Name="Title" Height="170.1"/>
            <DataBand Name="Lines" Height="37.8" RowCount="{rows}"/>
            """, paperHeight: paperHeight, footerHeight: "661.5");
        var page = Assert.Single(layout.Pages);
        var footer = Assert.Single(page.Bands, band => band.Kind == ReportBandKind.ColumnFooter);
        Assert.Equal(expectedTop, footer.Bounds.Top, 4);
        Assert.Equal(175, footer.Bounds.Height, 4);
        Assert.Equal(paperHeight - 15, Assert.Single(page.Bands, band => band.Kind == ReportBandKind.PageFooter).Bounds.Top, 4);
    }

    /// <summary>每页可用正文高 45 毫米，只能容纳四行。换页和末页都应先预留两个尾带，再按各页行数定位栏尾。</summary>
    /// <returns>核对两页行数和尾带坐标的异步任务。</returns>
    [Fact]
    public async Task PaginationReservesBothFootersAndFollowsEachPageLastRow()
    {
        var layout = await LayoutAsync("""<DataBand Name="Rows" Height="37.8" RowCount="5"/>""");
        Assert.Equal([4, 1], layout.Pages.Select(page => page.Bands.Count(band => band.Kind == ReportBandKind.Data)));
        Assert.Equal([50d, 20d], layout.Pages.Select(page =>
            Assert.Single(page.Bands, band => band.Kind == ReportBandKind.ColumnFooter).Bounds.Top));
        Assert.All(layout.Pages, page =>
            Assert.Equal(65, Assert.Single(page.Bands, band => band.Kind == ReportBandKind.PageFooter).Bounds.Top, 4));
    }

    /// <summary>两栏三条记录占两行。整页叠加背景不能挤占正文或推低栏尾。</summary>
    /// <returns>核对分栏末行与栏尾衔接的异步任务。</returns>
    [Fact]
    public async Task ColumnFooterIgnoresOverlayAndFollowsLastColumnRow()
    {
        var layout = await LayoutAsync("""
            <OverlayBand Name="Background" Height="226.8"/>
            <DataBand Name="Rows" Height="37.8" RowCount="3" Columns.Count="2" Columns.Layout="AcrossThenDown"/>
            """);
        var page = Assert.Single(layout.Pages);
        Assert.Equal(70, Assert.Single(page.Bands, band => band.Kind == ReportBandKind.Overlay).Bounds.Bottom, 4);
        Assert.Equal(30, Assert.Single(page.Bands, band => band.Kind == ReportBandKind.ColumnFooter).Bounds.Top, 4);
    }

    /// <summary>末页的流式栏尾在整表汇总之前。明细换页时不重复汇总，显式贴底则保留固定栏尾位置。</summary>
    /// <param name="rows">明细行数，每行十毫米。</param>
    /// <param name="attribute">栏尾的可选贴底属性。</param>
    /// <param name="columnTop">末页栏尾纵坐标，单位毫米。</param>
    /// <param name="summaryTop">末页整表汇总纵坐标，单位毫米。</param>
    /// <returns>核对分页、带顺序及组件位置的异步任务。</returns>
    [Theory]
    [InlineData(1, "", 20d, 30d)]
    [InlineData(5, "", 20d, 30d)]
    [InlineData(1, "PrintOnBottom=\"true\"", 55d, 20d)]
    public async Task LastPagePlacesFlowingColumnFooterBeforeSummary(int rows, string attribute, double columnTop, double summaryTop)
    {
        var layout = await LayoutAsync($"""
            <DataBand Name="Rows" Height="37.8" RowCount="{rows}"/>
            <ReportSummaryBand Name="Summary" Height="47.25">
              <TextObject Name="Signature" Top="9.45" Width="75.6" Height="18.9" Text="复核"/>
            </ReportSummaryBand>
            """, attribute);
        Assert.Equal(rows == 5 ? 2 : 1, layout.Pages.Count);
        var page = layout.Pages[^1];
        var footer = Assert.Single(page.Bands, band => band.Kind == ReportBandKind.ColumnFooter);
        var summary = Assert.Single(layout.Pages.SelectMany(p => p.Bands), band => band.Kind == ReportBandKind.ReportSummary);
        Assert.Equal(columnTop, footer.Bounds.Top, 4);
        Assert.Equal(columnTop + 2.5, Assert.Single(footer.Components).Bounds.Top, 4);
        Assert.Equal(summaryTop, summary.Bounds.Top, 4);
        Assert.Equal(summaryTop + 2.5, Assert.Single(summary.Components).Bounds.Top, 4);
        Assert.Equal(columnTop < summaryTop, page.Bands.IndexOf(footer) < page.Bands.IndexOf(summary));
        Assert.Equal(65, Assert.Single(page.Bands, band => band.Kind == ReportBandKind.PageFooter).Bounds.Top, 4);
    }

    /// <summary>严格导入内存模板，上下各留 10 毫米，固定页脚高 5 毫米。</summary>
    /// <param name="body">合成的正文及可选背景定义。</param>
    /// <param name="attribute">栏尾的可选定位属性。</param>
    /// <param name="paperHeight">纸高，单位毫米。</param>
    /// <param name="footerHeight">使用 FRX 原生单位和小数点表示的栏尾高度。</param>
    /// <returns>按物理页排列的布局结果。</returns>
    private static async Task<ReportLayoutDocument> LayoutAsync(string body, string attribute = "", int paperHeight = 80, string footerHeight = "37.8")
    {
        string template = $"""
            <Report>
              <ReportPage Name="Main" PaperHeight="{paperHeight}" TopMargin="10" BottomMargin="10">
                {body}
                <ColumnFooterBand Name="Subtotal" Height="{footerHeight}" {attribute}>
                  <TextObject Name="Label" Top="9.45" Width="75.6" Height="18.9" Text="小计"/>
                </ColumnFooterBand>
                <PageFooterBand Name="Page" Height="18.9"/>
              </ReportPage>
            </Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(template));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new ReportLoadOptions { RejectUnsupportedContent = true });
        return await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
    }
}

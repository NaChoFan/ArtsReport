using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>确认原生标题子带及其中的地图进入真实布局，并且不随页眉重复。</summary>
public sealed class FrxTitleChildBandTests
{
    /// <summary>从原生模板导入两级标题子带，经保存重开后核对地图多边形、两种页眉顺序和后续分页。</summary>
    /// <param name="titleFirst">为真时整组标题位于页眉前，为假时位于页眉后。</param>
    /// <returns>完成 FRX 往返、分页和 HTML 内容断言的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TitleChildrenRetainMapAndPrintOnlyOnce(bool titleFirst)
    {
        string template = $$"""
            <Report>
              <ReportPage Name="Main" PaperHeight="100" TopMargin="10" BottomMargin="10" TitleBeforeHeader="{{titleFirst}}">
                <ReportTitleBand Name="Title" Width="718.2" Height="37.8">
                  <ChildBand Name="MapSection" Width="718.2" Height="75.6">
                    <MapObject Name="Area" Width="226.8" Height="75.6">
                      <MapLayer Name="Regions" ArtsReport.GeoJson='{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]}'/>
                    </MapObject>
                    <ChildBand Name="AfterMap" Width="718.2" Height="18.9">
                      <TextObject Name="Caption" Text="MapCaption" Width="226.8" Height="18.9"/>
                    </ChildBand>
                  </ChildBand>
                </ReportTitleBand>
                <PageHeaderBand Name="Header" Height="18.9"/>
                <DataBand Name="Rows" Height="113.4" RowCount="2"/>
              </ReportPage>
            </Report>
            """;
        var serializer = new FrxReportTemplateSerializer();
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(template));
        var report = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var reopened = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new());
        Assert.Equal(2, layout.Pages.Count);
        var first = layout.Pages[0].Bands;
        var map = Assert.Single(first, band => band.SourceName == "MapSection");
        Assert.Equal(titleFirst ? 20 : 25, map.Bounds.Top, 4);
        Assert.Equal(titleFirst ? 40 : 45, Assert.Single(first, band => band.SourceName == "AfterMap").Bounds.Top, 4);
        Assert.Equal(titleFirst ? 45 : 10, Assert.Single(first, band => band.SourceName == "Header").Bounds.Top, 4);
        Assert.Equal(50, Assert.Single(first, band => band.SourceName == "Rows").Bounds.Top, 4);
        var content = Assert.IsType<ContainerLayoutContent>(Assert.Single(map.Components).Content);
        Assert.Contains(content.Components, item => item.Content is ShapeLayoutContent { Kind: ShapeKind.Polygon });
        Assert.DoesNotContain(layout.Pages[1].Bands, band => band.Kind is ReportBandKind.ReportTitle or ReportBandKind.Child);
        Assert.Single(layout.Pages[1].Bands, band => band.Kind == ReportBandKind.PageHeader);
        var html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        Assert.Contains("MapCaption", Encoding.UTF8.GetString(html.Content));
    }
}

using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>验证原生 FRX 报表标题与页眉的输出次序及保存往返。</summary>
public sealed class FrxTitleOrderTests
{
    /// <summary>缺省标题在页眉前，显式属性可覆盖。换页时只重复页眉，首条明细位置不随顺序变化。</summary>
    /// <param name="attribute">原生标题顺序属性，空串表示未声明。</param>
    /// <param name="titleFirst">是否先排标题。</param>
    /// <returns>完成读取、保存、再加载及两页布局核对的异步任务。</returns>
    [Theory]
    [InlineData("", true)]
    [InlineData("TitleBeforeHeader=\"true\"", true)]
    [InlineData("TitleBeforeHeader=\"false\"", false)]
    public async Task FirstPageHonorsTitleBeforeHeaderAcrossRoundTrip(string attribute, bool titleFirst)
    {
        string template = $"""
            <Report>
              <ReportPage Name="Main" PaperHeight="50" TopMargin="10" BottomMargin="10" {attribute}>
                <ReportTitleBand Name="Title" Height="37.8"/>
                <PageHeaderBand Name="Header" Height="28.35"/>
                <DataBand Name="Rows" Height="37.8" RowCount="2"/>
              </ReportPage>
            </Report>
            """;
        var serializer = new FrxReportTemplateSerializer();
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(template));
        var report = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        Assert.Equal(titleFirst, report.Pages[0].TitleBeforeHeader);
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var restored = await serializer.ReadAsync(output, new());
        Assert.Equal(titleFirst, restored.Pages[0].TitleBeforeHeader);
        var pages = (await new ReportLayoutEngine().LayoutAsync(restored, new())).Pages;
        Assert.Equal(2, pages.Count);
        var first = pages[0].Bands;
        Assert.Equal(titleFirst ? 10 : 17.5, Assert.Single(first, b => b.Kind == ReportBandKind.ReportTitle).Bounds.Top, 4);
        Assert.Equal(titleFirst ? 20 : 10, Assert.Single(first, b => b.Kind == ReportBandKind.PageHeader).Bounds.Top, 4);
        Assert.Equal(27.5, Assert.Single(first, b => b.Kind == ReportBandKind.Data).Bounds.Top, 4);
        Assert.DoesNotContain(pages[1].Bands, b => b.Kind == ReportBandKind.ReportTitle);
        Assert.Equal(10, Assert.Single(pages[1].Bands, b => b.Kind == ReportBandKind.PageHeader).Bounds.Top, 4);
    }
}

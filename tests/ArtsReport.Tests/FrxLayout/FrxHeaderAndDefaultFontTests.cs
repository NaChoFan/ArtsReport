using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>用独立的合成 FRX 核对页眉收缩、分隔线、正文起点和未指定字体的测量来源。</summary>
public sealed class FrxHeaderAndDefaultFontTests
{
    /// <summary>固定带和子带的奇偶页选择互相独立。首页和末页不得额外显示另一个页眉。</summary>
    /// <param name="roundTrip">是否先往返保存为 FRX。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlternatingHeaderChildUsesOnlyOnePageNumber(bool roundTrip)
    {
        var report = await LoadAsync("""
            <PageHeaderBand Name="Right" Height="18.9" PrintOn="FirstPage, LastPage, OddPages">
              <TextObject Name="OddNumber" Width="94.5" Height="18.9" Text="[PageN]"/>
              <ChildBand Name="Left" Height="28.35" PrintOn="FirstPage, LastPage, EvenPages">
                <TextObject Name="EvenNumber" Width="94.5" Height="18.9" Text="[PageN]"/>
              </ChildBand>
            </PageHeaderBand>
            <DataBand Name="Rows" Height="60.48" RowCount="4"/>
            """);
        if (roundTrip)
        {
            FrxReportTemplateSerializer serializer = new();
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        Assert.Equal(ReportPageParity.Even, report.Pages[0].Bands.Single(b => b.Name == "Right").PageParity);
        Assert.Equal(ReportPageParity.Odd, report.Pages[0].Bands.Single(b => b.Name == "Left").PageParity);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(4, layout.Pages.Count);
        for (int i = 0; i < 4; i++)
        {
            var page = layout.Pages[i];
            var header = Assert.Single(page.Bands, b => b.Kind == ReportBandKind.PageHeader);
            Assert.Equal(i % 2 == 0 ? "Left" : "Right", header.SourceName);
            Assert.Equal(i % 2 == 0 ? "EvenNumber" : "OddNumber", Assert.Single(header.Components).SourceName);
            Assert.Equal(i % 2 == 0 ? 17.5 : 15, Assert.Single(page.Bands, b => b.Kind == ReportBandKind.Data).Bounds.Top, 4);
        }
    }

    /// <summary>没有子带时仍应用固定区域的奇偶选择，第二页应释放页眉页脚的九毫米。</summary>
    [Fact]
    public async Task StandaloneOddHeaderAndFooterReserveSpaceOnlyOnOddPages()
    {
        var report = await LoadAsync("""
            <PageHeaderBand Name="Head" Height="18.9" PrintOn="EvenPages"/>
            <DataBand Name="Rows" Height="34.02" RowCount="5"/>
            <PageFooterBand Name="Foot" Height="15.12" PrintOn="OddPages"/>
            """);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal(2, layout.Pages[0].Bands.Count(b => b.Kind == ReportBandKind.Data));
        Assert.Single(layout.Pages[0].Bands, b => b.Kind == ReportBandKind.PageFooter);
        Assert.Equal(3, layout.Pages[1].Bands.Count);
        Assert.All(layout.Pages[1].Bands, b => Assert.Equal(ReportBandKind.Data, b.Kind));
    }

    /// <summary>末线随正文上移。仅允许页眉收缩时后续明细紧随末线，新页按实测高度重新计算容量。</summary>
    /// <param name="shrink">页眉级收缩声明，独立于内部文字的收缩。</param>
    /// <param name="height">预期的页眉占高，单位毫米。</param>
    /// <param name="pages">三条明细应占用的页数。</param>
    [Theory]
    [InlineData(true, 5.81, 2)]
    [InlineData(false, 12, 3)]
    public async Task RepeatedPageHeadersAdvanceToTheirMeasuredBottom(bool shrink, double height, int pages)
    {
        var report = await LoadAsync($"""
            <PageHeaderBand Name="Header" Height="45.36" CanShrink="{shrink}">
              <TextObject Name="Caption" Top="7.56" Width="189" Height="37.8" Font="Arial, 9pt" Text="标签" CanShrink="true"/>
              <LineObject Name="Rule" Top="45.36" Width="189" ShiftMode="Always"/>
            </PageHeaderBand>
            <DataBand Name="Rows" Height="37.8" RowCount="3">
              <TextObject Name="Item" Width="189" Height="18.9" Text="正文"/>
            </DataBand>
            """);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(pages, layout.Pages.Count);
        Assert.Equal(3, layout.Pages.Sum(page => page.Bands.Count(item => item.Kind == ReportBandKind.Data)));
        foreach (var page in layout.Pages)
        {
            var header = Assert.Single(page.Bands, item => item.Kind == ReportBandKind.PageHeader);
            Assert.Equal(height, header.Bounds.Height, 4);
            var caption = Assert.Single(header.Components, item => item.SourceName == "Caption");
            var rule = Assert.Single(header.Components, item => item.SourceName == "Rule");
            Assert.Equal(caption.Bounds.Bottom, rule.Bounds.Top, 4);
            Assert.Equal(15.81, rule.Bounds.Top, 4);
            var rows = page.Bands.Where(item => item.Kind == ReportBandKind.Data).ToArray();
            Assert.NotEmpty(rows);
            for (int i = 0; i < rows.Length; i++)
                Assert.Equal(header.Bounds.Bottom + 10 * i, rows[i].Bounds.Top, 4);
        }
        Assert.Equal(12, report.Pages[0].Bands[0].Height, 4);
    }

    /// <summary>旧宿主未写字体时使用 Arial。命名样式、内联字体及普通 SDK 保留其原有优先级。</summary>
    [Theory]
    [InlineData(true, "Arial")]
    [InlineData(false, null)]
    public async Task DefaultFontIsAppliedBeforeStylesOnlyInLegacyLayout(bool legacy, string? expected)
    {
        var report = await LoadAsync("""
            <DataBand Name="Rows" Height="37.8" RowCount="2" CanShrink="true">
              <TextObject Name="Default" Width="113.4" Height="37.8" Text="标签1" CanShrink="true"/>
              <TextObject Name="Styled" Left="113.4" Width="113.4" Height="37.8" Text="样式2" Style="Label" CanShrink="true"/>
              <TextObject Name="Explicit" Left="226.8" Width="113.4" Height="37.8" Font="Example, 10pt" Text="指定3" CanShrink="true"/>
            </DataBand>
            """);
        report.Styles.Add(new() { Name = "Label", FontFamily = "Named" });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { UseLegacyTextLayout = legacy, TextMeasurer = new LegacyMetricProbe() });
        var rows = Assert.Single(layout.Pages).Bands.Where(item => item.Kind == ReportBandKind.Data).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal(expected, row.Components[0].FontFamily);
            Assert.Equal("Named", row.Components[1].FontFamily);
            Assert.Equal("Example", row.Components[2].FontFamily);
        });
        Assert.Null(report.Pages[0].Bands[0].Components[0].FontFamily);
    }

    private static async Task<ReportDocument> LoadAsync(string bands)
    {
        string xml = $"""
            <Report><ReportPage Name="Page" PaperHeight="50" TopMargin="10" BottomMargin="10">
              {bands}
            </ReportPage></Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}

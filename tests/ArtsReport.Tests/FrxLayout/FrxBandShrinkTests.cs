using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>按 FRX 中带与组件各自声明的收缩规则核对正文高度、分页和组尾坐标。</summary>
public sealed class FrxBandShrinkTests
{
    /// <summary>显式开启收缩时每行去除底部留白，仍保留行首偏移。缺省和关闭时保留设计高度。</summary>
    /// <param name="attribute">待验证的带级收缩声明。</param>
    /// <param name="rowHeight">每条记录实际占用的毫米高度。</param>
    /// <param name="pages">预留栏尾后预期的物理页数。</param>
    /// <returns>验证紧跟正文的栏尾位置及分页结果的异步任务。</returns>
    [Theory]
    [InlineData("CanShrink=\"true\"", 7.5, 1)]
    [InlineData("CanShrink=\"false\"", 10, 2)]
    [InlineData("", 10, 2)]
    public async Task TrailingSpaceAffectsPaginationOnlyWhenRetained(string attribute, double rowHeight, int pages)
    {
        ReportDocument report = await ReadAsync($"""
            <DataBand Name="Rows" Height="37.8" RowCount="3" {attribute}>
              <TextObject Name="Item" Top="9.45" Width="94.5" Height="18.9" Text="明细"/>
            </DataBand>
            <ColumnFooterBand Name="End" Height="18.9"/>
            """, 50);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(pages, layout.Pages.Count);
        Assert.Equal(3, layout.Pages.SelectMany(page => page.Bands).Count(band => band.Kind == ReportBandKind.Data));
        foreach (var page in layout.Pages)
        {
            var rows = page.Bands.Where(band => band.Kind == ReportBandKind.Data).ToArray();
            Assert.All(rows, row => Assert.Equal(rowHeight, row.Bounds.Height, 4));
            Assert.Equal(10 + rows.Length * rowHeight,
                Assert.Single(page.Bands, band => band.Kind == ReportBandKind.ColumnFooter).Bounds.Top, 4);
        }
        Assert.Equal(10, report.Pages[0].Bands[0].Height, 4);
    }

    /// <summary>带高必须取可见组件在文本测量和位移完成后的最大底边。收缩后的布局不得裁掉更高的内容。</summary>
    /// <returns>核对收缩、隐藏和超过设计高度三种情况的异步任务。</returns>
    [Fact]
    public async Task RuntimeBoundsAreMeasuredAfterTextAndShift()
    {
        ReportDocument report = await ReadAsync("""
            <DataBand Name="Rows" Height="160.65" CanShrink="true" RowCount="2">
              <TextObject Name="Value" Top="9.45" Width="200" Height="113.4" CanShrink="true" Text="短文本"/>
              <TextObject Name="Next" Top="122.85" Width="200" Height="18.9" Text="下行" ShiftMode="Always"/>
              <TextObject Name="Hidden" Height="160.65" Width="75.6" Visible="false" Text="隐藏"/>
            </DataBand>
            <ReportSummaryBand Name="End" Height="9.45" CanShrink="true">
              <TextObject Name="Total" Width="75.6" Height="28.35" Text="合计"/>
            </ReportSummaryBand>
            """);
        var page = Assert.Single((await new ReportLayoutEngine().LayoutAsync(report, new())).Pages);
        var rows = page.Bands.Where(band => band.SourceName == "Rows").ToArray();
        Assert.Equal(2, rows.Length);
        foreach (var row in rows)
        {
            var text = Assert.Single(row.Components, component => component.SourceName == "Value");
            var next = Assert.Single(row.Components, component => component.SourceName == "Next");
            Assert.InRange(text.Bounds.Height, 1, 10);
            Assert.Equal(text.Bounds.Bottom, next.Bounds.Top, 4);
            Assert.Equal(next.Bounds.Bottom, row.Bounds.Bottom, 4);
        }
        Assert.Equal(rows[0].Bounds.Bottom, rows[1].Bounds.Top, 4);
        Assert.Equal(7.5, Assert.Single(page.Bands, band => band.SourceName == "End").Bounds.Height, 4);
    }

    /// <summary>零高度的横线可以出现在组尾，省略组尾高度时不应额外插入整块空白。</summary>
    /// <param name="height">原生组尾高度属性，空字符串代表未声明。</param>
    /// <param name="expected">组尾实际占高，单位毫米。</param>
    /// <returns>核对组尾横线和随后汇总坐标的异步任务。</returns>
    [Theory]
    [InlineData("", 0)]
    [InlineData("Height=\"37.8\"", 10)]
    public async Task GroupFooterWithOnlyHorizontalRuleUsesDeclaredHeight(string height, double expected)
    {
        ReportDocument report = await ReadAsync($"""
            <GroupHeaderBand Name="Group" Condition="[Items.Key]">
              <DataBand Name="Rows" Height="28.35" DataSource="Items"/>
              <GroupFooterBand Name="End" {height}><LineObject Name="Rule" Width="189"/></GroupFooterBand>
            </GroupHeaderBand>
            <ReportSummaryBand Name="Summary" Height="18.9"/>
            """);
        var context = new ReportExecutionContext();
        context.SetTable(new ReportDataTable("Items", [new ReportDataRow(new Dictionary<string, object?> { ["Key"] = "A" })]));
        var page = Assert.Single((await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context })).Pages);
        var footer = Assert.Single(page.Bands, band => band.SourceName == "End");
        Assert.Equal(17.5, Assert.Single(footer.Components).Bounds.Top, 4);
        Assert.Equal(expected, footer.Bounds.Height, 4);
        Assert.Equal(17.5 + expected, Assert.Single(page.Bands, band => band.SourceName == "Summary").Bounds.Top, 4);
    }

    /// <summary>三种模板格式的收缩标志均独立于组件标志，往返后仍保留设计高度。</summary>
    /// <returns>逐格式写入、重读和核对属性的异步任务。</returns>
    [Fact]
    public async Task ShrinkFlagSurvivesTemplateRoundTrips()
    {
        ReportDocument report = await ReadAsync("""
            <DataBand Name="Rows" Height="37.8" CanShrink="true"><TextObject Name="Label" Text="保留"/></DataBand>
            """);
        IReportTemplateSerializer[] serializers =
            [new FrxReportTemplateSerializer(), new XmlReportTemplateSerializer(), new JsonReportTemplateSerializer()];
        foreach (var serializer in serializers)
        {
            using var buffer = new MemoryStream();
            await serializer.WriteAsync(report, buffer, new());
            buffer.Position = 0;
            var copy = await serializer.ReadAsync(buffer, new());
            var band = Assert.Single(Assert.Single(copy.Pages).Bands);
            Assert.True(band.CanShrink);
            Assert.False(Assert.Single(band.Components).CanShrink);
            Assert.Equal(10, band.Height, 4);
        }
    }

    /// <summary>严格读取内存 FRX，使用固定的页边距，避免不同纸张默认值干扰高度断言。</summary>
    /// <param name="bands">报表页面内合成的带定义。</param>
    /// <param name="height">纸张高度，单位毫米。</param>
    /// <returns>由正式兼容层导入的模板模型。</returns>
    private static async Task<ReportDocument> ReadAsync(string bands, int height = 180)
    {
        string xml = $"""
            <Report>
              <Dictionary><TableDataSource Name="Items" ReferenceName="ds.Items" Enabled="true">
                <Column Name="Key" DataType="System.String"/>
              </TableDataSource></Dictionary>
              <ReportPage Name="Page" PaperHeight="{height}" TopMargin="10" BottomMargin="10">{bands}</ReportPage>
            </Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}

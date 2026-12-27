using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>验证可收缩正文带中内部数据页的完整行高、分栏尾行与父带边界。</summary>
public sealed class FrxSubreportShrinkTests
{
    /// <summary>相邻三个正文带采用不同占位与行高。奇数记录的最后半行仍占完整的高度。</summary>
    /// <param name="rows">每个内部数据页的记录数。</param>
    /// <param name="first">第一组结束位置，单位毫米。</param>
    /// <param name="second">第二组结束位置，单位毫米。</param>
    /// <param name="third">第三组结束位置，单位毫米。</param>
    /// <returns>核对单页、各道边界和子项相对坐标的异步任务。</returns>
    [Theory]
    [InlineData(1, 22.5, 36.5, 51.5)]
    [InlineData(2, 22.5, 36.5, 51.5)]
    [InlineData(3, 30, 51.5, 76.5)]
    public async Task FullColumnRowsReplaceThePlaceholderOnce(int rows, double first, double second, double third)
    {
        ReportDocument report = await LoadAsync("""
            <DataBand Name="First" CanShrink="true" Height="37.8">
              <TextObject Name="Label1" Width="75.6" Height="37.8" Text="第一组"/>
              <SubreportObject Name="Detail1" Left="75.6" Top="9.45" Width="94.5" Height="18.9" ReportPage="ShortRows"/>
            </DataBand>
            <DataBand Name="Second" CanShrink="true" Height="94.5">
              <TextObject Name="Label2" Width="75.6" Height="43.47" Text="第二组"/>
              <SubreportObject Name="Detail2" Left="75.6" Top="9.45" Width="94.5" Height="18.9" ReportPage="ShortRows"/>
            </DataBand>
            <DataBand Name="Third" CanShrink="true" Height="85.05">
              <SubreportObject Name="Detail3" Left="75.6" Top="18.9" Width="425.25" Height="66.15" ReportPage="LongRows"/>
            </DataBand>
            """);
        var layout = await LayoutAsync(report, rows);
        var page = Assert.Single(layout.Pages);
        double[] expected = [first, second, third];
        Assert.Equal(4, page.Bands.Count);
        for (int index = 0; index < expected.Length; index++)
        {
            var band = page.Bands[index];
            Assert.Equal(expected[index], band.Bounds.Bottom, 4);
            Assert.Equal(expected[index], page.Bands[index + 1].Bounds.Top, 4);
            var holder = Assert.Single(band.Components, c => c.Content is SubreportLayoutContent);
            var children = Assert.IsType<SubreportLayoutContent>(holder.Content).ExpandedComponents;
            Assert.Equal(rows, children.Count);
            // 负 Top 的首行应落在可裁剪的子报表框内，同时留住相对纸面的纵坐标。
            Assert.Equal(index == 1 ? 4 : 2.5, holder.Bounds.Top - band.Bounds.Top, 4);
            Assert.Equal(0, children[0].Bounds.Top, 4);
            Assert.All(children, child => Assert.InRange(child.Bounds.Bottom, 0, holder.Bounds.Height));
            Assert.Equal(expected[index], holder.Bounds.Bottom, 4);
            if (rows > 1) Assert.Equal(50, children[1].Bounds.Left, 4);
            if (rows > 2) Assert.Equal(index == 2 ? 10 : 7.5, children[2].Bounds.Top, 4);
        }
        Assert.Equal(-2.5, report.Pages[1].Bands[0].Components[0].Top, 4);
    }

    /// <summary>同一带内并列的两个独立子页没有唯一替换点，保留各自相对带顶的坐标。</summary>
    /// <returns>验证两个独立布局容器位置的异步任务。</returns>
    [Fact]
    public async Task ParallelSubreportsKeepIndependentOrigins()
    {
        ReportDocument report = await LoadAsync("""
            <DataBand Name="Row" CanShrink="true" Height="75.6">
              <SubreportObject Name="A" Top="18.9" Width="94.5" Height="18.9" ReportPage="ShortRows"/>
              <SubreportObject Name="B" Left="378" Top="28.35" Width="94.5" Height="37.8" ReportPage="LongRows"/>
            </DataBand>
            """);
        var page = Assert.Single((await LayoutAsync(report, 1)).Pages);
        var row = page.Bands[0];
        Assert.Equal(5, row.Components[0].Bounds.Top - row.Bounds.Top, 4);
        Assert.Equal(7.5, row.Components[1].Bounds.Top - row.Bounds.Top, 4);
    }

    /// <summary>创建两个列宽相同、行高不同的内部数据页。每页首项都向上偏移两点五毫米。</summary>
    /// <param name="body">主页用于嵌入数据页的带定义。</param>
    /// <returns>经严格 FRX 导入的报表模型。</returns>
    private static async Task<ReportDocument> LoadAsync(string body)
    {
        string xml = $"""
            <Report>
              <Dictionary><TableDataSource Name="Rows" ReferenceName="ds.Rows" Enabled="true">
                <Column Name="Code" DataType="System.Int32"/>
              </TableDataSource></Dictionary>
              <ReportPage Name="Host" TopMargin="10">
                {body}
                <ReportSummaryBand Name="Summary" Height="18.9"/>
              </ReportPage>
              <ReportPage Name="ShortRows">
                <DataBand Name="Items" DataSource="Rows" Height="28.35" Columns.Count="2" Columns.Width="189">
                  <TextObject Name="AValue" Top="-9.45" Width="94.5" Height="18.9" Text="短行"/>
                </DataBand>
              </ReportPage>
              <ReportPage Name="LongRows">
                <DataBand Name="Other" DataSource="Rows" Height="37.8" Columns.Count="2" Columns.Width="189">
                  <TextObject Name="BValue" Top="-9.45" Width="94.5" Height="18.9" Text="长行"/>
                </DataBand>
              </ReportPage>
            </Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }

    /// <summary>每个调用单独注册指定行数，避免与其他测试共享数据或分页状态。</summary>
    /// <param name="report">带有内部数据页的模板。</param>
    /// <param name="count">每张子页引用的数据行数。</param>
    /// <returns>已经完成分栏和对子页定位的布局快照。</returns>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, int count)
    {
        var context = new ReportExecutionContext();
        context.SetTable(new ReportDataTable("Rows", Enumerable.Range(1, count)
            .Select(number => new ReportDataRow(new Dictionary<string, object?> { ["Code"] = number }))));
        return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context });
    }
}

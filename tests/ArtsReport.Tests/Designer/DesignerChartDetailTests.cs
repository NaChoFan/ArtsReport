using System.Net;
using System.Text.RegularExpressions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证图表扇区按当前预览的聚合键选择明细，保留模板的隐藏页与参数默认值。</summary>
public sealed class DesignerChartDetailTests
{
    private const string Data = """
        {"version":1,"dataSources":{"Orders":[
          {"Shop":"North","Units":3},{"Shop":"South","Units":8},{"Shop":"North","Units":4}
        ]}}
        """;

    /// <summary>主图按店铺聚合，点击一个扇区显示该店铺的所有订单，返回后旧编号不再有效。</summary>
    /// <param name="kind">使用相同明细规则的圆形图表类型。</param>
    /// <returns>完成原生模板读取、预览与返回的任务。</returns>
    [Theory]
    [InlineData("Pie")]
    [InlineData("Doughnut")]
    public async Task GroupedSliceOpensOnlyItsOwnOrders(string kind)
    {
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(Source(kind), "chart.frx", Data);
        Assert.Null(state.ErrorMessage);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        var buttons = Regex.Matches(html, """<g data-arts-matrix-detail="([a-f0-9]{32})" role="button" tabindex="0" aria-label="([^"]+)">""");
        Assert.Equal(2, buttons.Count);
        Assert.StartsWith("North 7", buttons[0].Groups[2].Value);
        Assert.StartsWith("South 8", buttons[1].Groups[2].Value);
        Assert.DoesNotContain("ORDER-", html);
        if (kind == "Doughnut") Assert.Contains("""</g><circle cx="50" cy="34" r="9" fill="#fff"/>""", html);

        await state.OpenMatrixDetailAsync("South");
        Assert.False(state.InMatrixDetail);
        await state.OpenMatrixDetailAsync(buttons[0].Groups[1].Value);
        Assert.Null(state.ErrorMessage);
        Assert.True(state.InComponentDetail);
        string detail = WebUtility.HtmlDecode(state.PreviewHtml)!;
        Assert.Contains("Selected-North", detail);
        Assert.Contains("ORDER-3", detail);
        Assert.Contains("ORDER-4", detail);
        Assert.DoesNotContain("ORDER-8", detail);
        Assert.False(state.Report.Pages[1].Visible);
        Assert.Null(Assert.Single(state.Report.Parameters).DefaultValue);
        await state.BackFromMatrixDetailAsync();
        Assert.Null(state.ErrorMessage);
        await state.OpenMatrixDetailAsync(buttons[1].Groups[1].Value);
        Assert.False(state.InMatrixDetail);
        Assert.Contains("chart-object", state.PreviewHtml);
    }

    /// <summary>明细页只允许以分类为值的声明式绑定，显式值不由分类覆盖。</summary>
    [Fact]
    public async Task ExplicitValueDoesNotBecomeACategoryCommand()
    {
        var state = new DesignerState();
        string template = Source("Doughnut").Replace("Hyperlink.Kind=", "Hyperlink.Value=\"South\" Hyperlink.Kind=", StringComparison.Ordinal);
        await state.OpenTemplateWithPreviewDataAsync(template, "fixed.frx", Data);
        Assert.Null(state.ErrorMessage);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("<path ", html);
        Assert.DoesNotContain("<g data-arts-matrix-detail=", html);
    }

    /// <summary>原生环形图保留标题、外侧标线和分离环片，点击标签仍传原始店铺名。</summary>
    /// <returns>验证原生样式读取和明细过滤的任务。</returns>
    [Fact]
    public async Task ExplodedRingRetainsTheNativeTitleAndCategory()
    {
        string style = Convert.ToBase64String("""
            <Chart>
              <Series><Series Name="A" ChartType="Doughnut" Label="#VALX: #VALY" CustomProperties="PieLabelStyle=Outside"/></Series>
              <Titles><Title Text="Units by shop"/></Titles>
            </Chart>
            """u8);
        string template = Source("Doughnut")
            .Replace("ChartType=\"Doughnut\"", $"ChartData=\"{style}\"", StringComparison.Ordinal)
            .Replace("GroupBy=", "PieExplode=\"BiggestValue\" GroupBy=", StringComparison.Ordinal);
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(template, "ring.frx", Data);
        Assert.Null(state.ErrorMessage);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains(">Units by shop</text>", html);
        Assert.Contains("<polyline points=", html);
        Assert.Contains(">South: 8</text>", html);
        Assert.Contains(">North: 7</text>", html);
        string token = Regex.Match(html, """<g data-arts-matrix-detail="([a-f0-9]{32})" [^>]*aria-label="South """).Groups[1].Value;
        Assert.NotEmpty(token);
        await state.OpenMatrixDetailAsync(token);
        Assert.Null(state.ErrorMessage);
        Assert.Contains("Selected-South", state.PreviewHtml);
        Assert.Contains("ORDER-8", state.PreviewHtml);
        Assert.DoesNotContain("ORDER-3", state.PreviewHtml);
    }

    /// <summary>独立的小型测试输入，不包含演示报表或运行时生成的交互编号。</summary>
    private static string Source(string kind) => $$"""
        <Report>
          <Dictionary>
            <TableDataSource Name="Orders" ReferenceName="Orders" Enabled="true">
              <Column Name="Shop" DataType="System.String"/>
              <Column Name="Units" DataType="System.Int32"/>
            </TableDataSource>
            <Parameter Name="Selection" DataType="System.String"/>
          </Dictionary>
          <ReportPage Name="Main">
            <ReportTitleBand Name="Title" Height="160">
              <MSChartObject Name="Sales" Width="300" Height="160" ChartType="{{kind}}" DataSource="Orders"
                   Hyperlink.Kind="DetailPage" Hyperlink.DetailPageName="Detail" Hyperlink.ReportParameter="Selection">
                <MSChartSeries Name="SalesSeries" GroupBy="XValue" XValue="[Orders.Shop]" YValue1="[Orders.Units]"/>
              </MSChartObject>
            </ReportTitleBand>
          </ReportPage>
          <ReportPage Name="Detail" Visible="false">
            <ReportTitleBand Name="DetailTitle" Height="30">
              <TextObject Name="Selected" Width="240" Height="30" Text="Selected-[Selection]"/>
            </ReportTitleBand>
            <DataBand Name="OrderRows" DataSource="Orders" Filter="[Orders.Shop] == [Selection]" Height="30">
              <TextObject Name="Order" Width="240" Height="30" Text="ORDER-[Orders.Units]"/>
            </DataBand>
          </ReportPage>
        </Report>
        """;
}

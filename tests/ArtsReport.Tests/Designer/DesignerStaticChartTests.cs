using System.Text;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>静态系列只使用模板内的固定分类，不得掩盖真实数据源的空结果。</summary>
public sealed class DesignerStaticChartTests
{
    /// <summary>多值固定点和图形类型应经过模板保存、重开、预览完整保留。</summary>
    /// <param name="file">再次打开的模板文件名。</param>
    /// <returns>完成保存重开和图形检查的任务。</returns>
    [Theory]
    [InlineData("static.frx")]
    [InlineData("static.artsreport.json")]
    public async Task StaticCandlesKeepAllCoordinates(string file)
    {
        var editor = new DesignerState();
        await editor.OpenTemplateAsync(Source(false), "native.frx");
        Assert.Null(editor.ErrorMessage);
        string saved = await editor.SaveTemplateAsync(file);
        Assert.Null(editor.ErrorMessage);
        var reopened = new DesignerState();
        await reopened.OpenTemplateAsync(saved, file);
        Assert.Null(reopened.ErrorMessage);
        var chart = Assert.IsType<ChartObject>(reopened.Report.Pages[0].Bands[0].Components.Single());
        var series = Assert.Single(chart.Series);
        Assert.Equal("Candlestick", series.FrxOptions["StaticChartType"]);
        Assert.Equal("A=4,1,2,3;B=5,2,3,4", series.FrxOptions["StaticPoints"]);
        string html = await reopened.PreviewHtmlAsync();
        Assert.Null(reopened.ErrorMessage);
        Assert.DoesNotContain("图表未找到可用数据源", html);
        Assert.Contains(">A</text>", html);
        Assert.Contains(">B</text>", html);
        Assert.Contains("<rect ", html);
    }

    /// <summary>带字段绑定时只保存真实数据源的表达式，固定点不能进入布局。</summary>
    [Fact]
    public async Task BoundChartIgnoresSamplePoints()
    {
        var editor = new DesignerState();
        await editor.OpenTemplateWithPreviewDataAsync(Source(true), "bound.frx", """{"version":1,"dataSources":{"Sales":[]}}""");
        Assert.Null(editor.ErrorMessage);
        var chart = Assert.IsType<ChartObject>(editor.Report.Pages[0].Bands[0].Components.Single());
        Assert.DoesNotContain("StaticPoints", Assert.Single(chart.Series).FrxOptions.Keys);
        string html = await editor.PreviewHtmlAsync();
        Assert.Null(editor.ErrorMessage);
        Assert.DoesNotContain(">A</text>", html);
    }

    /// <summary>价格图使用原生类型和绘图选项，连续同向的点不会增加转折，反转不足一格时也不会绘制半格砖。</summary>
    /// <param name="kind">原生价格系列类型。</param>
    /// <returns>读取静态数据并验证几何形状的任务。</returns>
    [Theory]
    [InlineData("Renko")]
    [InlineData("Kagi")]
    public async Task StaticPriceSeriesUsesDataDrivenGeometry(string kind)
    {
        string style = Convert.ToBase64String(Encoding.UTF8.GetBytes($$"""
            <Chart><Series><Series Name="Trend" ChartType="{{kind}}" CustomProperties="BoxSize=2, ReversalAmount=1">
              <Points><DataPoint AxisLabel="Start" YValues="10"/><DataPoint AxisLabel="First" YValues="14"/>
                <DataPoint AxisLabel="Next" YValues="16"/><DataPoint AxisLabel="Last" YValues="13"/></Points>
            </Series></Series></Chart>
            """));
        var editor = new DesignerState();
        await editor.OpenTemplateAsync($$"""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Header" Height="160">
              <MSChartObject Name="Prices" Width="280" Height="160" ChartData="{{style}}"/>
            </ReportTitleBand></ReportPage></Report>
            """, "prices.frx");
        Assert.Null(editor.ErrorMessage);
        string html = await editor.PreviewHtmlAsync();
        Assert.Null(editor.ErrorMessage);
        if (kind == "Renko")
            Assert.Equal(4, html.Split("<rect ", StringSplitOptions.None).Length - 1);
        else
        {
            Assert.Contains(">Start</text>", html);
            Assert.Contains(">First</text>", html);
            Assert.DoesNotContain(">Next</text>", html);
            Assert.Contains(">Last</text>", html);
        }
    }

    /// <summary>独立的两点原生输入，绑定与静态系列共用相同图形数据。</summary>
    private static string Source(bool bound)
    {
        string style = Convert.ToBase64String(Encoding.UTF8.GetBytes("""
            <Chart><Series><Series Name="Prices" ChartType="Candlestick">
              <Points><DataPoint AxisLabel="A" YValues="4,1,2,3"/><DataPoint AxisLabel="B" YValues="5,2,3,4"/></Points>
            </Series></Series><Titles><Title Text="Unit prices"/></Titles></Chart>
            """));
        string source = bound ? "DataSource=\"Sales\"" : "";
        string expression = bound ? "YValue1=\"[Sales.Units]\"" : "";
        string dictionary = bound ? """
            <Dictionary>
              <TableDataSource Name="Sales" ReferenceName="Sales" Enabled="true"><Column Name="Units" DataType="System.Int32"/></TableDataSource>
            </Dictionary>
            """ : "";
        return $$"""
            <Report>{{dictionary}}<ReportPage Name="Page"><ReportTitleBand Name="Title" Height="150">
              <MSChartObject Name="Trend" Width="260" Height="150" ChartData="{{style}}" {{source}}>
                <MSChartSeries Name="Prices" {{expression}}/>
              </MSChartObject>
            </ReportTitleBand></ReportPage></Report>
            """;
    }
}

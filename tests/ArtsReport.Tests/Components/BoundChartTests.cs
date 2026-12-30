using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>用独立系列、非示例字段和真实分页检查分组后排名、环形外标与非等距时间轴。</summary>
public sealed class BoundChartTests
{
    /// <summary>先合并同一地区再取前两项，按合计金额降序，原生余项颜色和独立的尾条在重开后保持。</summary>
    /// <param name="extension">用于往返的产品格式。</param>
    /// <returns>真实准备、网页、PNG 及 PDF 绘制任务。</returns>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task RankAfterGroupingAndKeepRemainderLast(string extension)
    {
        const string metadata = """
            <Chart PaletteCustomColors="20, 40, 60">
              <Series><Series ChartType="Bar" Label=" #VALX: #VALY{C} "/></Series>
              <Titles><Title Visible="False"/></Titles><Legends><Legend Enabled="False"/></Legends>
            </Chart>
            """;
        var source = Chart(metadata, """
            GroupBy="XValue" SortBy="YValue" Collect="TopN" CollectValue="2"
            CollectedItemText="Rest" CollectedItemColor="CadetBlue"
            """);
        var loaded = await ReadAsync(source);
        IReportTemplateSerializer serializer = extension switch
        {
            "json" => new JsonReportTemplateSerializer(), "xml" => new XmlReportTemplateSerializer(),
            _ => new FrxReportTemplateSerializer(),
        };
        using var saved = new MemoryStream();
        await serializer.WriteAsync(loaded, saved, new());
        saved.Position = 0;
        var report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var (chart, layout, html) = await RenderAsync(report, [("A", 18), ("B", 24), ("A", 20), ("C", 16), ("D", 17)]);
        Assert.Equal(ChartKind.HorizontalBar, chart.Kind);
        Assert.Equal(new[] { "A", "B", "Rest" }, chart.Points.Select(p => p.Category));
        Assert.Equal(new double[] { 38, 24, 33 }, chart.Points.Select(p => p.Value));
        Assert.True(chart.Points[^1].IsCollected);
        Assert.Empty(chart.Title);
        Assert.False(chart.ShowLegend);
        Assert.Contains("fill=\"#14283c\"", html);
        Assert.Contains("fill=\"#5f9ea0\"", html);
        Assert.Contains("data-chart-category=\"Rest\" data-chart-value=\"33\"", html);
        Assert.True(ChartPngEncoder.TryEncode(chart, 120, 70, out var png));
        Assert.True(png.Length > 100);
        var pdf = await new PdfReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.True(pdf.Content.AsSpan().StartsWith("%PDF-"u8));
    }

    /// <summary>未设置原生标题时不以对象名占位。环图按类别合计后输出有渐变的同心弧、引线和可复制标签。</summary>
    /// <returns>通过 Web 输出检查数据、标签和同心圆半径的异步任务。</returns>
    [Fact]
    public async Task RingLabelsUsePhysicalAspectAndDoNotDisplayComponentName()
    {
        const string metadata = """
            <Chart Palette="SeaGreen"><Series><Series ChartType="Doughnut" Label="#VALX\n #VALY{C}"
              CustomProperties="PieLineColor=-9868951, PieLabelStyle=Outside, PieDrawingStyle=Concave"/></Series>
              <Titles><Title Visible="False" Text="hidden"/></Titles></Chart>
            """;
        var document = await ReadAsync(Chart(metadata, """GroupBy="XValue" SortBy="YValue" SortOrder="Descending" """));
        var (chart, _, html) = await RenderAsync(document, [("East", 3), ("West", 9), ("East", 12)]);
        Assert.Equal(new double[] { 15, 9 }, chart.Points.Select(p => p.Value));
        Assert.Contains("preserveAspectRatio=\"xMidYMid meet\"", html);
        Assert.Contains("<linearGradient", html);
        Assert.Contains("stroke=\"#696969\"", html);
        Assert.Contains(">East</text>", html);
        Assert.DoesNotContain(">Graph</text>", html);
        Assert.DoesNotContain(">hidden</text>", html);
        Assert.Matches(@"A(\d+(?:\.\d+)?) \1 0 0 1", html);
    }

    /// <summary>两笔金额之和落在分位中点的两侧，分别验证逐点双精度求和与标签格式化的次序。</summary>
    /// <returns>核对分组后的原始数值和预览中的两种舍入方向。</returns>
    [Fact]
    public async Task CurrencyLabelsFormatAfterDoubleAggregation()
    {
        const string metadata = """
            <Chart><Series><Series ChartType="Bar" YValueType="Double" Label="#VALX: #VALY{C}"/></Series></Chart>
            """;
        var document = await ReadAsync(Chart(metadata, """GroupBy="XValue" SortBy="XValue" """));
        var (chart, _, html) = await RenderAsync(document, [("A", .01m), ("B", .03m), ("A", .035m), ("B", .005m)]);
        Assert.True(chart.Points[0].Value > .045);
        Assert.True(chart.Points[1].Value < .035);
        string labels = System.Net.WebUtility.HtmlDecode(html);
        Assert.Contains($"A: {.05m:C2}", labels);
        Assert.Contains($"B: {.03m:C2}", labels);
    }

    /// <summary>排序系列先排列分类明细再汇总，未排序系列按首次出现顺序汇总。分位中点能检出两者的组内累加次序。</summary>
    /// <returns>通过原生绑定系列比较最终显示顺序和货币分位。</returns>
    [Fact]
    public async Task SortedSeriesGroupByKeyBeforeSummingWhileUnsortedKeepsSourceOrder()
    {
        const string metadata = """
            <Chart><Series><Series ChartType="Bar" YValueType="Double" Label="#VALX: #VALY{C}"/></Series></Chart>
            """;
        var entries = Enumerable.Range(0, 20).Select(i => i % 2 != 0 ? ("B", 1m)
            : ("A", i switch { 0 => .01m, 4 => .02m, 16 => .005m, _ => 0m })).ToArray();
        var sorted = await ReadAsync(Chart(metadata, """GroupBy="XValue" SortBy="YValue" SortOrder="Descending" """));
        var unsorted = await ReadAsync(Chart(metadata, """GroupBy="XValue" """));
        var (ranked, _, rankedHtml) = await RenderAsync(sorted, entries);
        var (source, _, sourceHtml) = await RenderAsync(unsorted, entries);
        Assert.Equal(new[] { "B", "A" }, ranked.Points.Select(p => p.Category));
        Assert.Equal(new[] { "A", "B" }, source.Points.Select(p => p.Category));
        Assert.Contains($"A: {.04m:C2}", System.Net.WebUtility.HtmlDecode(rankedHtml));
        Assert.Contains($"A: {.03m:C2}", System.Net.WebUtility.HtmlDecode(sourceHtml));
    }

    /// <summary>多级主从路径必须指向末端表中真实的计算字段名，不能把每条明细当成一个空姓名分组。</summary>
    /// <returns>严格导入后核对根分类表达式与系列表达式。</returns>
    [Fact]
    public async Task NestedAliasBindsToDeclaredCalculatedColumn()
    {
        const string source = """
            <Report><Dictionary>
              <TableDataSource Name="Agents" Enabled="true">
                <Column Name="First" DataType="System.String"/>
                <Column Name="Computed" Alias="Caption" Calculated="true" DataType="System.String" Expression="[Agents.First]"/>
              </TableDataSource></Dictionary>
              <ReportPage Name="Main"><ReportTitleBand Name="B" Height="160">
                <MSChartObject Name="Graph" Width="240" Height="150" DataSource="Lines">
                  <MSChartSeries Name="Revenue" GroupBy="XValue" XValue="[Lines.Invoices.Agents.Caption]" YValue1="[Lines.Amount]"/>
                </MSChartObject>
              </ReportTitleBand></ReportPage>
            </Report>
            """;
        var report = await ReadAsync(source);
        var chart = Assert.IsType<ChartObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("[Fields.Invoices.Agents.Computed]", chart.CategoryExpression);
        Assert.Equal(chart.CategoryExpression, Assert.Single(chart.Series).CategoryExpression);
    }

    /// <summary>跨过缺失月份时按真实日期拉长横轴，未发生交易的月份不插入零值，FastLine 不绘制模板中遗留的标记。</summary>
    /// <returns>用三个非连续日期组验证时间轴与线型。</returns>
    [Fact]
    public async Task SparklineKeepsCalendarGapsAndIgnoresLegacyMarker()
    {
        var metadata = Convert.ToBase64String(Encoding.UTF8.GetBytes("""
            <Chart><Series><Series ChartType="FastLine" MarkerStyle="Circle" XValueType="Date"/></Series></Chart>
            """));
        var report = await ReadAsync($"""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Title" Height="80">
              <SparklineObject Name="Spark" Width="310" Height="60" DataSource="Rows" ChartData="{metadata}">
                <MSChartSeries GroupBy="Months" SortBy="XValue" GroupFunction="Count" XValue="[Rows.Key]" YValue1="[Rows.Amount]"/>
              </SparklineObject>
            </ReportTitleBand></ReportPage></Report>
            """);
        var (chart, _, html) = await RenderAsync(report, [("2024-06-08", 9), ("2024-01-02", 4), ("2024-02-01", 5), ("2024-01-18", 19)]);
        Assert.Equal(new double[] { 2, 1, 1 }, chart.Points.Select(p => p.Value));
        Assert.Equal("None", Assert.Single(chart.Series).MarkerStyle);
        Assert.Contains("stroke=\"#418cf0\" stroke-width=\"1\"", html);
        Assert.DoesNotContain("<circle", html);
        var path = Regex.Match(html, "<path d=\"M([^\"]+)\"");
        Assert.True(path.Success);
        var x = path.Groups[1].Value.Split('L').Select(segment => double.Parse(segment.Split(' ')[0], CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(3, x.Length);
        Assert.InRange((x[2] - x[1]) / (x[1] - x[0]), 3.89, 3.92);

        // 单月 15 笔时主刻度从 2 变为 5。纵轴上界应为 20，峰值在绘图区的四分之一高度。
        var rows = Enumerable.Repeat(("2024-01-01", 1m), 15).Append(("2024-02-01", 1m)).ToArray();
        var (_, _, higher) = await RenderAsync(report, rows);
        var axis = Regex.Match(higher, """<svg viewBox="0 0 [\d.]+ ([\d.]+)"[^>]*><path d="M[\d.]+ ([\d.]+)L""");
        Assert.True(axis.Success);
        double height = double.Parse(axis.Groups[1].Value, CultureInfo.InvariantCulture);
        double peak = double.Parse(axis.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.InRange(peak / height, .264, .266);
    }

    private static string Chart(string metadata, string grouping) => $"""
        <Report><ReportPage Name="P"><ReportTitleBand Name="Title" Height="270">
          <MSChartObject Name="Graph" Width="470" Height="260" DataSource="Rows" ChartData="{Convert.ToBase64String(Encoding.UTF8.GetBytes(metadata))}">
            <MSChartSeries Name="Amounts" XValue="[Rows.Key]" YValue1="[Rows.Amount]" {grouping}/>
          </MSChartObject>
        </ReportTitleBand></ReportPage></Report>
        """;

    private static async Task<ReportDocument> ReadAsync(string source)
    {
        using var xml = new MemoryStream(Encoding.UTF8.GetBytes(source));
        return await new FrxReportTemplateSerializer().ReadAsync(xml, new() { RejectUnsupportedContent = true });
    }

    private static async Task<(ChartLayoutContent Chart, ReportLayoutDocument Layout, string Html)> RenderAsync(
        ReportDocument report, (string Key, decimal Amount)[] entries)
    {
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", entries.Select(item => new ReportDataRow(
            new Dictionary<string, object?> { ["Key"] = item.Key, ["Amount"] = item.Amount })).ToList()));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
        var chart = Assert.IsType<ChartLayoutContent>(Assert.Single(layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components)).Content);
        var rendered = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        return (chart, layout, Encoding.UTF8.GetString(rendered.Content));
    }
}

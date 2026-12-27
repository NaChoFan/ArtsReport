using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Layout;

/// <summary>图表按实际系列表同步关系导航源，不能只切行而保留宿主带的另一源。</summary>
public sealed class ChartRelationRowContextTests
{
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"ParentId":1},{"ParentId":2}],"Other":[{"ParentId":1}],"Parents":[{"Id":1,"Name":"RIGHT_A","Amount":100},{"Id":2,"Name":"RIGHT_B","Amount":200}],"WrongParents":[{"Id":1,"Name":"DECOY_A","Amount":900},{"Id":2,"Name":"DECOY_B","Amount":901}]}}""";

    private static (DesignerState State, ChartObject Chart) Create(string mode)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        foreach (string name in new[] { "Rows", "Other", "Parents", "WrongParents" })
            state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Rows", ParentDataSourceName = "Parents", ChildColumns = "ParentId", ParentColumns = "Id" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Other", ParentDataSourceName = "WrongParents", ChildColumns = "ParentId", ParentColumns = "Id" });
        ChartObject chart = new() { Name = "RelatedChart", Width = 90, Height = 35, Kind = ChartKind.Bar, Title = "关系图", CategoryExpression = "[Fields.Parent.Name]", ValueExpression = "[Fields.Parent.Amount]",
            DataSourceName = mode == "fallback" ? null : mode == "series" ? "Other" : "Rows" };
        if (mode == "series") chart.Series.Add(new() { Name = "OwnRows", DataSourceName = "Rows", ValueExpression = "[Fields.Parent.Amount]" });
        page.Bands.Add(new() { Name = "Host", Kind = ReportBandKind.Data, DataSourceName = "Other", Height = 45, Components = [chart,
            new TextObject { Name = "After", Top = 36, Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        return (state, chart);
    }

    /// <summary>显式图表源、系列覆盖及首表回退都必须用实际表导航分类/数值；结束恢复宿主源以便后续组件正常求值。</summary>
    [Theory]
    [InlineData("chart")][InlineData("series")][InlineData("fallback")]
    public async Task ChartRelationsUseResolvedSeriesTable(string mode)
    {
        var (state, definition) = Create(mode); string before = await state.CaptureSavePointAsync();
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        var chart = Assert.IsType<ChartLayoutContent>(Assert.Single(components, item => item.SourceName == "RelatedChart").Content);
        var series = Assert.Single(chart.Series);
        Assert.Equal(new[] { "RIGHT_A", "RIGHT_B" }, series.Points.Select(point => point.Category));
        Assert.Equal(new[] { 100d, 200d }, series.Points.Select(point => point.Value));
        Assert.Equal("DECOY_A", Assert.IsType<TextLayoutContent>(Assert.Single(components, item => item.SourceName == "After").Content).Text);
        Assert.Null(context.CurrentRow); Assert.Null(context.CurrentDataSourceName);
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        // 当前HTML柱图不输出分类文字；验证实际SVG柱形而非假定标签存在，布局分类和值的严格断言仍保留。
        var chartSvg = System.Text.RegularExpressions.Regex.Matches(html, @"<svg\b[\s\S]*?</svg>")
            .Select(match => System.Xml.Linq.XElement.Parse(match.Value)).Single(element => (string?)element.Attribute("aria-label") == "关系图");
        var bars = chartSvg.Elements("rect").Skip(1).ToArray(); Assert.Equal(2, bars.Length);
        Assert.Equal(new[] { 19d, 38d }, bars.Select(bar => double.Parse(bar.Attribute("height")!.Value, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Null(state.ErrorMessage);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        Assert.Equal(mode == "fallback" ? null : mode == "series" ? "Other" : "Rows", definition.DataSourceName);
    }

    /// <summary>同一图表的不同系列分别导航自己的源，不能把第一系列的关系起点泄漏到第二系列。</summary>
    [Fact]
    public async Task DifferentSeriesKeepIndependentRelationOrigins()
    {
        var (state, chart) = Create("chart");
        chart.Series = [new() { Name = "RowsSeries", DataSourceName = "Rows", ValueExpression = "[Fields.Parent.Amount]" },
            new() { Name = "OtherSeries", DataSourceName = "Other", ValueExpression = "[Fields.Parent.Amount]" }];
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var content = Assert.IsType<ChartLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components), component => component.SourceName == "RelatedChart").Content);
        Assert.Equal(2, content.Series.Count);
        Assert.Equal(new[] { "RIGHT_A", "RIGHT_B" }, content.Series[0].Points.Select(point => point.Category));
        Assert.Equal(new[] { 100d, 200d }, content.Series[0].Points.Select(point => point.Value));
        Assert.Equal(new[] { "DECOY_A" }, content.Series[1].Points.Select(point => point.Category));
        Assert.Equal(new[] { 900d }, content.Series[1].Points.Select(point => point.Value));
        Assert.Null(context.CurrentRow); Assert.Null(context.CurrentDataSourceName);
    }
}

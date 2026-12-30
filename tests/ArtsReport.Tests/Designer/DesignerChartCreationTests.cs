using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Tests.Fixtures;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>从空白页经实际工具箱、属性命令和字典命令建立图表、迷你图与读数仪表，不依赖安装目录中的模板。</summary>
public sealed class DesignerChartCreationTests
{
    private const string Owners = """[{"Key":1,"Progress":73},{"Key":2,"Progress":42}]""";
    private const string Items = """
        [{"Owner":1,"Date":"2026-02-07","Id":15},{"Owner":1,"Date":"2026-01-02","Id":16},
         {"Owner":1,"Date":"2026-01-06","Id":17},{"Owner":2,"Date":"2026-01-01","Id":20},
         {"Owner":2,"Date":"2026-02-03","Id":23},{"Owner":2,"Date":"2026-02-06","Id":24}]
        """;
    private const string Preview = """{"version":1,"dataSources":{"Owners":""" + Owners + ",\"Items\":" + Items + "}}";

    /// <summary>两行主表各自按月统计自己的明细。保存、重开、设计预览和打印准备都必须保留相反的折线趋势。</summary>
    /// <param name="extension">本次自行生成的模板格式。</param>
    /// <returns>异步执行设计、序列化、预览和实际准备页验证。</returns>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task SparklineUsesOnlyCurrentOwnersItems(string extension)
    {
        var (state, chart, series) = CreateSparkline();
        Assert.False(chart.ShowLegend || chart.ShowMajorGridLines || chart.ShowMinorGridLines);
        Assert.Equal(ChartKind.Line, chart.Kind);
        Assert.Equal(string.Empty, chart.Title);
        state.SetChartGrouping(chart, series, "Months", "Count", "XValue");
        state.SetChartLink(chart, series, "[Owners.Key]", "[Items.Owner]");
        string inspector = await RenderAsync<PropertyInspector>(state);
        Assert.Contains("按年月汇总", inspector);
        Assert.Contains("应用等值关联", inspector);
        Assert.Contains("[Owners.Key] == [Items.Owner]", inspector);
        string name = "trend." + extension;
        string saved = await state.SaveTemplateAsync(name);
        Assert.Null(state.ErrorMessage);
        var reopened = new DesignerState();
        await reopened.OpenTemplateWithPreviewDataAsync(saved, name, Preview);
        Assert.Null(reopened.ErrorMessage);
        var loaded = Assert.Single(reopened.Report.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).OfType<ChartObject>());
        Assert.Equal(string.Empty, loaded.Title);
        Assert.Equal("[Owners.Key] == [Items.Owner]", Assert.Single(loaded.Series).FrxOptions["Filter"]);
        string html = await reopened.PreviewHtmlAsync();
        Assert.Null(reopened.ErrorMessage);
        Assert.Contains("points=\"8,16 92,35\"", html);
        Assert.Contains("points=\"8,35 92,16\"", html);
        using var report = new Report();
        await report.LoadContentAsync(saved, name);
        report.RegisterJsonData("Owners", Owners);
        report.RegisterJsonData("Items", Items);
        var layout = await report.PrepareAsync();
        var charts = layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components)
            .Select(c => c.Content).OfType<ChartLayoutContent>().ToArray();
        Assert.Equal(2, charts.Length);
        Assert.Equal([2d, 1d], Assert.Single(charts[0].Series).Points.Select(p => p.Value));
        Assert.Equal([1d, 2d], Assert.Single(charts[1].Series).Points.Select(p => p.Value));
        Assert.NotEmpty(await report.RenderPageAsync(layout, 0));
    }

    /// <summary>字段及源改名保留主从关联。错误来源拒绝提交，排序与方向一次撤销，旧编辑器不能在撤销后继续编辑。</summary>
    /// <returns>等待设计器快照还原。</returns>
    [Fact]
    public async Task LinkTracksRenamesAndGroupingIsOneEdit()
    {
        var (state, chart, series) = CreateSparkline();
        state.SetChartLink(chart, series, "[Items.Owner]", "[Owners.Key]");
        Assert.Empty(series.FrxOptions);
        state.SetChartLink(chart, series, "[Owners.Key]", "[Items.Owner]");
        var owners = state.Report.DataSources[0];
        state.UpdateDataFieldName(owners, owners.Fields[0], "Code");
        state.UpdateDataSourceName(state.Report.DataSources[1], "History");
        Assert.Equal("[Owners.Code] == [History.Owner]", series.FrxOptions["Filter"]);
        state.SetChartGrouping(chart, series, "XValue", "Sum", "YValueDescending");
        Assert.Equal("YValue", series.FrxOptions["SortBy"]);
        Assert.Equal("Descending", series.FrxOptions["SortOrder"]);
        await state.UndoAsync();
        var restored = Assert.IsType<ChartObject>(state.SelectedComponent);
        var current = Assert.Single(restored.Series);
        Assert.Equal("Filter", Assert.Single(current.FrxOptions).Key);
        state.SetChartGrouping(chart, series, "Months", "Count", "XValue");
        Assert.Equal("XValue", series.FrxOptions["GroupBy"]);
        state.SetChartLink(restored, current, null, null);
        Assert.Empty(current.FrxOptions);
    }

    /// <summary>从工具箱插入普通图表，选择字典字段并添加系列。八种根类型都有对应的画布示意和有数据的预览。</summary>
    /// <returns>依次渲染设计时画布和运行时预览。</returns>
    [Fact]
    public async Task ChartKindsUseDistinctCanvasAndBoundData()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        var band = state.Report.Pages.Single().Bands.Single(b => b.Kind == ReportBandKind.Data);
        state.BeginComponentToolDrag(DesignerToolKind.Chart);
        state.DrawPaletteItem(band, 5, 5, 80, 38);
        var chart = Assert.IsType<ChartObject>(state.SelectedComponent);
        Assert.Null(chart.DataSourceName);
        var items = AddSource(state, "Items", "Owner", "Date", "Id");
        string[] fields = state.ChartFields(items.Name);
        state.EditChart(chart, item =>
        {
            item.DataSourceName = items.Name;
            item.CategoryExpression = fields[1];
            item.ValueExpression = fields[2];
        });
        state.AddChartSeries(chart);
        Assert.Equal("[Items.Id]", Assert.Single(chart.Series).ValueExpression);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Items":""" + Items + "}}"), state.ErrorMessage);
        foreach (ChartKind kind in Enum.GetValues<ChartKind>())
        {
            state.EditChart(chart, item => item.Kind = kind);
            string canvas = await RenderAsync<ChartCanvasPreview>(state, ParameterView.FromDictionary(new Dictionary<string, object?> { ["Chart"] = chart }));
            Assert.Contains(DesignerState.ChartKindName(kind) + "示意图", canvas);
            string html = await state.PreviewHtmlAsync();
            Assert.Null(state.ErrorMessage);
            Assert.Contains("viewBox=\"0 0 100 60\"", html);
            Assert.DoesNotContain("无图表数据", html);
            Assert.DoesNotContain("图表未", html);
        }
    }

    /// <summary>从空白模板拖绘仪表、绑定当前行，三种样式的读数均由同一数据带的两条记录分别生成。</summary>
    /// <param name="kind">待验证的仪表样式。</param>
    /// <returns>渲染实际属性面板和 HTML 预览。</returns>
    [Theory]
    [InlineData(GaugeKind.Radial)]
    [InlineData(GaugeKind.Linear)]
    [InlineData(GaugeKind.Simple)]
    public async Task GaugeReadsSelectedBandField(GaugeKind kind)
    {
        var state = new DesignerState();
        state.NewBlankReport();
        var owners = AddSource(state, "Owners", "Key", "Progress");
        var band = state.Report.Pages.Single().Bands.Single(b => b.Kind == ReportBandKind.Data);
        state.BindDataSourceToBand(owners, band);
        state.BeginComponentToolDrag(DesignerToolKind.Gauge);
        state.DrawPaletteItem(band, 5, 5, 42, 23);
        var gauge = Assert.IsType<GaugeObject>(state.SelectedComponent);
        state.EditGauge(gauge, item => { item.Kind = kind; item.Expression = state.ChartFields(owners.Name)[1]; });
        string inspector = await RenderAsync<PropertyInspector>(state);
        Assert.Contains("读数字段", inspector);
        Assert.Contains("[Owners.Progress]", inspector);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Owners":""" + Owners + "}}"), state.ErrorMessage);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains(">73<", html);
        Assert.Contains(">42<", html);
    }

    /// <summary>使用空白报表、字典和工具箱入口新增拥有独立明细来源的迷你图。</summary>
    /// <returns>当前设计器、选中的组件及其首个可编辑系列。</returns>
    private static (DesignerState State, ChartObject Chart, ChartSeriesDefinition Series) CreateSparkline()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        var owners = AddSource(state, "Owners", "Key", "Progress");
        var items = AddSource(state, "Items", "Owner", "Date", "Id");
        var band = state.Report.Pages.Single().Bands.Single(b => b.Kind == ReportBandKind.Data);
        state.BindDataSourceToBand(owners, band);
        state.BeginComponentToolDrag(DesignerToolKind.Sparkline);
        state.DrawPaletteItem(band, 5, 5, 55, 12);
        var chart = Assert.IsType<ChartObject>(state.SelectedComponent);
        var series = Assert.Single(chart.Series);
        state.EditChart(chart, item =>
        {
            item.DataSourceName = items.Name;
            series.CategoryExpression = state.ChartFields(items.Name)[1];
            series.ValueExpression = state.ChartFields(items.Name)[2];
        });
        return (state, chart, series);
    }

    /// <summary>通过数据字典命令声明外部输入的结构，不把业务行写入模板。</summary>
    /// <param name="state">当前空白设计器。</param>
    /// <param name="name">唯一数据源名。</param>
    /// <param name="fields">业务字段名，日期按文本传给按月汇总功能。</param>
    /// <returns>已登记且启用的数据源。</returns>
    private static ReportDataSource AddSource(DesignerState state, string name, params string[] fields)
    {
        state.AddDataSource();
        var source = state.Report.DataSources.Last();
        state.UpdateDataSourceName(source, name);
        state.UpdateDataSourceKind(source, ReportDataSourceKind.Object);
        foreach (string key in fields)
        {
            state.AddDataField(source);
            var field = source.Fields.Last();
            state.UpdateDataFieldName(source, field, key);
            state.UpdateDataField(field, item => item.DataType = key == "Date" ? "System.String" : "System.Int32");
        }
        return source;
    }

    /// <summary>使用 Blazor 的实际组件渲染属性区或画布，不调用浏览器脚本。</summary>
    /// <typeparam name="T">需要检查的设计器组件。</typeparam>
    /// <param name="state">保留当前选择的设计器状态。</param>
    /// <param name="parameters">可选的组件参数。</param>
    /// <returns>解码后的可见标记。</returns>
    private static async Task<string> RenderAsync<T>(DesignerState state, ParameterView? parameters = null) where T : IComponent
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<T>(parameters ?? ParameterView.Empty)).ToHtmlString()));
    }
}

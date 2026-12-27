using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer;

/// <summary>独立取数组件改名按声明源，不借宿主带；多系列共享分类不能因改一张表破坏另一张表。</summary>
public sealed class FieldRenameIndependentSourceTests
{
    private const string Original = "[Fields.Amount]";
    private const string Renamed = "[Fields.Total]";
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"Amount":3}],"Other":[{"Amount":9}]}}""";

    /// <summary>图表内容只服从自有声明源，空源不猜首表；组件自身条件仍由宿主行决定。</summary>
    [Theory]
    [InlineData(null, false)][InlineData("", false)][InlineData(" ", false)][InlineData("Other", false)][InlineData("Missing", false)][InlineData("Rows", true)]
    public void ChartSourceDoesNotInheritBandDuringRename(string? declared, bool changes)
    {
        var (state, source, field, band) = Create();
        ChartObject chart = new() { DataSourceName = declared, CategoryExpression = Original, ValueExpression = Original,
            Series = [new() { ValueExpression = Original }], ConditionalFormats = [new() { Condition = Original + " > 0" }] };
        band.Components.Add(chart); state.UpdateDataFieldName(source, field, "Total");
        Assert.Equal(changes ? Renamed : Original, chart.CategoryExpression);
        Assert.Equal(changes ? Renamed : Original, chart.ValueExpression);
        Assert.Equal(changes ? Renamed : Original, chart.Series[0].ValueExpression);
        Assert.Null(chart.Series[0].CategoryExpression);
        Assert.Equal(Renamed + " > 0", chart.ConditionalFormats[0].Condition);
    }

    /// <summary>Matrix空源和其他自有源不随宿主改名；明确目标源的维度/值/过滤仍应维护。</summary>
    [Theory]
    [InlineData(null, false)][InlineData("", false)][InlineData(" ", false)][InlineData("Other", false)][InlineData("Missing", false)][InlineData("Rows", true)]
    public void MatrixSourceDoesNotInheritBandDuringRename(string? declared, bool changes)
    {
        var (state, source, field, band) = Create();
        MatrixObject matrix = new() { DataSourceName = declared, RowExpression = Original, ColumnExpression = Original,
            ValueExpression = Original, FilterExpression = Original + " > 0", RowDimensions = [new() { Expression = Original }],
            ConditionalFormats = [new() { Condition = Original + " > 0" }] };
        band.Components.Add(matrix); state.UpdateDataFieldName(source, field, "Total");
        string expected = changes ? Renamed : Original;
        Assert.Equal(expected, matrix.RowExpression); Assert.Equal(expected, matrix.ColumnExpression);
        Assert.Equal(expected, matrix.ValueExpression); Assert.Equal(expected + " > 0", matrix.FilterExpression);
        Assert.Equal(expected, matrix.RowDimensions[0].Expression);
        Assert.Equal(Renamed + " > 0", matrix.ConditionalFormats[0].Condition);
    }

    /// <summary>共享分类按每个系列实际声明源保持语义；必要覆盖同事务，前后Layout点值/HTML及撤销重做均验。</summary>
    [Theory]
    [InlineData("Rows")][InlineData("Other")][InlineData(null)]
    public async Task SharedCategoryKeepsBothSourceMeanings(string? chartSource)
    {
        var (state, source, field, band) = Create();
        ChartObject chart = new() { Name = "RenameChart", Title = "改名隔离", Kind = ChartKind.Bar, Width = 90, Height = 35,
            DataSourceName = chartSource, CategoryExpression = Original, ValueExpression = Original,
            Series = [new() { Name = "RowsSeries", DataSourceName = "Rows", ValueExpression = Original },
                new() { Name = "OtherSeries", DataSourceName = "Other", ValueExpression = Original }] };
        band.Components.Add(chart); await AssertPointsAsync(state);
        state.UpdateDataFieldName(source, field, "Total");
        Assert.Equal(chartSource == "Rows" ? Renamed : Original, chart.CategoryExpression);
        Assert.Equal(Renamed, chart.Series[0].ValueExpression); Assert.Equal(Original, chart.Series[1].ValueExpression);
        Assert.Equal(chartSource == "Rows" ? null : Renamed, chart.Series[0].CategoryExpression);
        Assert.Equal(chartSource == "Rows" ? Original : null, chart.Series[1].CategoryExpression);
        Assert.Equal("Amount", field.Path); await AssertPointsAsync(state);
        await state.UndoAsync(); Assert.False(state.CanUndo);
        var restored = Assert.IsType<ChartObject>(Assert.Single(state.Report.Pages[0].Bands[0].Components));
        Assert.Equal(Original, restored.CategoryExpression); Assert.All(restored.Series, item => Assert.Null(item.CategoryExpression));
        await AssertPointsAsync(state); await state.RedoAsync(); await AssertPointsAsync(state);
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var svg = System.Text.RegularExpressions.Regex.Matches(html, @"<svg\b[\s\S]*?</svg>")
            .Select(match => System.Xml.Linq.XElement.Parse(match.Value)).Single(element => (string?)element.Attribute("aria-label") == "改名隔离");
        Assert.Equal(2, svg.Elements("rect").Skip(1).Count());
    }

    /// <summary>显式自有源在另一个宿主带仍可维护内容，组件自身条件则保留该宿主行语义。</summary>
    [Fact]
    public void ExplicitContentSourceDoesNotChangeForeignHostCondition()
    {
        var (state, source, field, band) = Create(); band.DataSourceName = "Other";
        ChartObject chart = new() { DataSourceName = "Rows", ValueExpression = Original, ConditionalFormats = [new() { Condition = Original + " > 0" }] };
        MatrixObject matrix = new() { DataSourceName = "Rows", ValueExpression = Original, ConditionalFormats = [new() { Condition = Original + " > 0" }] };
        band.Components.AddRange([chart, matrix]); state.UpdateDataFieldName(source, field, "Total");
        Assert.Equal(Renamed, chart.ValueExpression); Assert.Equal(Renamed, matrix.ValueExpression);
        Assert.Equal(Original + " > 0", chart.ConditionalFormats[0].Condition); Assert.Equal(Original + " > 0", matrix.ConditionalFormats[0].Condition);
    }

    private static async Task AssertPointsAsync(DesignerState state)
    {
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var chart = Assert.IsType<ChartLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        Assert.Equal(2, chart.Series.Count);
        var first = Assert.Single(chart.Series[0].Points); Assert.Equal("3", first.Category); Assert.Equal(3d, first.Value);
        var second = Assert.Single(chart.Series[1].Points); Assert.Equal("9", second.Category); Assert.Equal(9d, second.Value);
    }

    private static (DesignerState State, ReportDataSource Source, ReportDataField Field, ReportBand Band) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        ReportDataField field = new() { Name = "Amount", Path = "Amount", DataType = "Decimal" };
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [field] };
        state.Report.DataSources.Add(source); state.Report.DataSources.Add(new() { Name = "Other", Kind = ReportDataSourceKind.Sql,
            Query = "不执行", Fields = [new() { Name = "Amount", DataType = "Decimal" }] });
        ReportBand band = new() { Name = "Host", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 40 };
        page.Bands.Add(band); return (state, source, field, band);
    }
}

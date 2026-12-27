using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>图表逐记录分类/值失败定位实际模板属性，不猜动态数据点或业务行号。</summary>
public sealed class DesignerRuntimeChartExpressionTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";

    private static async Task<(DesignerState State, ChartObject Chart)> CreateAsync()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        ChartObject chart = new() { Name = "RuntimeChart", Width = 80, Height = 20, DataSourceName = "Rows",
            CategoryExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 30,
            Components = [new ContainerObject { Name = "Box", Width = 100, Height = 25, Components = [chart] }] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"C":"A","V":3}]}}"""));
        return (state, chart);
    }

    /// <summary>七种正式入口共享属性定位，点击选中实际图表，诊断及样例不进入保存点。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateValueProperty(string format)
    {
        var (state, chart) = await CreateAsync(); chart.ValueExpression = Bad;
        string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("RuntimeChart/ValueExpression/运行时表达式", issue.Path);
        Assert.DoesNotContain(Bad, issue.Message); state.SelectValidationIssue(issue); Assert.Same(chart, state.SelectedComponent);
        Assert.Null(state.SelectedTableCell); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>生效系列保留物理下标；分类继承仍定位消费它的系列，不被旧值属性或空系列覆盖。</summary>
    [Theory]
    [InlineData("CategoryExpression")][InlineData("系列/2/CategoryExpression")][InlineData("系列/2/ValueExpression")]
    public async Task EffectivePropertyKeepsPhysicalPosition(string property)
    {
        var (state, chart) = await CreateAsync();
        if (property == "CategoryExpression") chart.CategoryExpression = Bad;
        else
        {
            chart.ValueExpression = Bad;
            chart.Series = [new(), new() { ValueExpression = property.EndsWith("ValueExpression", StringComparison.Ordinal) ? Bad : "[Fields.V]" }];
            if (property.EndsWith("CategoryExpression", StringComparison.Ordinal)) chart.CategoryExpression = Bad;
        }
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("/" + property + "/运行时表达式", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(chart, state.SelectedComponent);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>有效系列覆盖旧属性，空系列中无效分类不会被实际求值或生成运行错误。</summary>
    [Fact]
    public async Task InactiveExpressionsDoNotInventFailure()
    {
        var (state, chart) = await CreateAsync(); chart.ValueExpression = Bad; chart.CategoryExpression = Bad;
        chart.Series = [new() { CategoryExpression = Bad }, new() { CategoryExpression = "[Fields.C]", ValueExpression = "[Fields.V]" }];
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>重复系列按实际第三物理位置通知，求值不重试、原异常先于组件通知，宿主上下文finally恢复。</summary>
    [Fact]
    public async Task RepeatedSeriesReportsActualOccurrenceAndOriginalError()
    {
        ChartSeriesDefinition shared = new() { CategoryExpression = "cat", ValueExpression = "value" };
        ChartObject chart = new() { Width = 80, Height = 20, DataSourceName = "Rows", Series = [new(), shared, shared] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 30, Components = [chart] }] }] };
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Host";
        int count = 0; List<string> calls = []; InvalidOperationException original = new("synthetic-only");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) =>
            {
                Assert.Equal("Rows", execution.CurrentDataSourceName);
                if (expression == "cat") return "A";
                return ++count == 1 ? 1 : throw original;
            },
            ChartExpressionFailure = (owner, property, failure) =>
            { Assert.Same(chart, owner); Assert.Equal("系列/3/ValueExpression", property); Assert.Same(original, failure); calls.Add("chart"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
        }));
        Assert.Same(original, error); Assert.Equal(2, count); Assert.Equal(new[] { "chart", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Host", context.CurrentDataSourceName);
    }

    /// <summary>分类和值的取消均不发错误观察通知，且恢复原运行行源。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task CancellationDoesNotNotifyChartFailure(bool category)
    {
        ChartObject chart = new() { Width = 80, Height = 20, DataSourceName = "Rows", CategoryExpression = category ? "cancel" : null, ValueExpression = "cancel" };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 30, Components = [chart] }] }] };
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()])); context.CurrentDataSourceName = "Host";
        int count = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context, EvaluateExpression = (_, _) => throw new OperationCanceledException(),
            ChartExpressionFailure = (_, _, _) => count++, ComponentFailure = (_, _) => count++,
        }));
        Assert.Equal(0, count); Assert.Equal("Host", context.CurrentDataSourceName);
    }

    /// <summary>相同ID的替代图表不能借旧诊断；下一次成功预览撤销旧运行问题。</summary>
    [Fact]
    public async Task ReplacedChartCannotBorrowOldTargetAndRetryClearsIssue()
    {
        var (state, chart) = await CreateAsync(); chart.ValueExpression = Bad;
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        var box = Assert.IsType<ContainerObject>(state.Report.Pages[0].Bands[0].Components[0]);
        ChartObject replacement = new() { Id = chart.Id, Name = chart.Name, Width = chart.Width, Height = chart.Height,
            DataSourceName = "Rows", CategoryExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        box.Components[0] = replacement;
        state.SelectValidationIssue(issue); Assert.NotSame(replacement, state.SelectedComponent);
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }
}

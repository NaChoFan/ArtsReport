using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>组件自身条件失败保留规则物理位置，不能误贴到正文片段、矩阵属性或普通表Cell。</summary>
public sealed class DesignerRuntimeComponentConditionTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"Amount":3}]}}""";

    private static async Task<(DesignerState State, TextObject Text)> CreateAsync()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        TextObject text = new() { Name = "ConditionText", Width = 60, Height = 5, Text = "正常正文",
            ConditionalFormats = [new(), new() { Condition = Bad, Background = "#ff0000" }] };
        var band = new ReportBand { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 20, Components = [text] };
        page.Bands.Add(band); state.SelectBand(band); Assert.True(await state.ApplyPreviewDataAsync(Payload)); return (state, text);
    }

    /// <summary>七格式记录组件第2条件，而非Text正文；诊断不入保存点且点击选择真实组件。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateComponentCondition(string format)
    {
        var (state, text) = await CreateAsync(); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result); var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("ConditionText/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        Assert.DoesNotContain(Bad, issue.Message); state.SelectValidationIssue(issue);
        Assert.Same(text, state.SelectedComponent); Assert.Null(state.SelectedTableCell); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>形状、容器、图表、矩阵及Table自身条件定位组件规则，不误认作分类、聚合或Cell错误。</summary>
    [Theory]
    [InlineData("shape")][InlineData("container")][InlineData("table")][InlineData("chart")][InlineData("matrix")]
    public async Task DifferentKindsKeepComponentRuleTarget(string kind)
    {
        var (state, text) = await CreateAsync();
        ReportComponent component = kind switch
        {
            "shape" => new ShapeObject(), "container" => new ContainerObject(),
            "chart" => new ChartObject { DataSourceName = "Rows", CategoryExpression = "[Fields.Amount]", ValueExpression = "[Fields.Amount]" },
            "matrix" => new MatrixObject { DataSourceName = "Rows", RowExpression = "[Fields.Amount]", ColumnExpression = "[Fields.Amount]", ValueExpression = "[Fields.Amount]" },
            _ => new TableObject { Columns = [new() { Width = 30 }], Rows = [new() { Height = 8, Cells = [new() { Text = "正常" }] }] },
        };
        component.Name = "OtherCondition"; component.Width = 60; component.Height = 10; component.ConditionalFormats = text.ConditionalFormats;
        state.Report.Pages[0].Bands[0].Components[0] = component;
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync()); var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("OtherCondition/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        Assert.Contains("组件自身条件", issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(component, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
    }

    /// <summary>子组件条件先失败时，外层容器通知不能覆盖深层目标或借父组件规则路径。</summary>
    [Fact]
    public async Task NestedChildKeepsFirstOwnedConditionTarget()
    {
        var (state, text) = await CreateAsync();
        state.Report.Pages[0].Bands[0].Components[0] = new ContainerObject { Name = "Box", Width = 80, Height = 15,
            Components = [text], ConditionalFormats = [new() { Condition = Bad }] };
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync()); var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("ConditionText/ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
    }

    /// <summary>正式组件条件Setter修正后旧问题失效，显式重供脱敏数据可完成完整预览。</summary>
    [Fact]
    public async Task FixAndResupplyCompletesPreview()
    {
        var (state, text) = await CreateAsync(); Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code); state.SelectValidationIssue(issue);
        state.SetComponentConditions(text, [new() { Condition = "[Fields.Amount] > 1", Background = "#00ff00" }]);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedComponent);
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.NotEmpty(html); Assert.Contains("#00ff00", html); Assert.Null(state.ErrorMessage);
    }

    /// <summary>重复条件第三位置单次失败，原异常先于组件通知；取消无通知，不借Cell或Matrix观察。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task RepeatedRuleKeepsOrdinalOriginalErrorAndCancellation(bool cancel)
    {
        var (state, text) = await CreateAsync(); ReportConditionalFormat shared = new() { Condition = Bad };
        text.ConditionalFormats = [new(), shared, shared];
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Host";
        Exception original = cancel ? new OperationCanceledException() : new InvalidOperationException("synthetic-only");
        int evaluations = 0; List<string> calls = [];
        Exception? error = await Record.ExceptionAsync(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context, EvaluateExpression = (_, _) => ++evaluations == 1 ? false : throw original,
            ComponentConditionFailure = (owner, ordinal, failure) =>
            { Assert.Same(text, owner); Assert.Equal(2, ordinal); Assert.Same(original, failure); calls.Add("condition"); },
            ComponentFailure = (owner, failure) => { Assert.Same(text, owner); Assert.Same(original, failure); calls.Add("component"); },
            TableCellConditionFailure = (_, _, _, _) => calls.Add("cell-condition"),
            MatrixExpressionFailure = (_, _, _) => calls.Add("matrix"),
        }));
        Assert.Same(original, error); Assert.Equal(2, evaluations);
        Assert.Equal(cancel ? Array.Empty<string>() : new[] { "condition", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Host", context.CurrentDataSourceName);
    }
}

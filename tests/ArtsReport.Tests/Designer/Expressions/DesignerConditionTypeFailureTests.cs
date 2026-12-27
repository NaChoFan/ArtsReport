using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>只将已知条件来源的非bool布局失败定位到规则，不能把任意布局异常都冒称为表达式问题。</summary>
public sealed class DesignerConditionTypeFailureTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":3}]}}""";

    private static async Task<(DesignerState State, ReportComponent Component, TableCell? Cell)> CreateAsync(string kind, string condition = "1")
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        List<ReportConditionalFormat> rules = [new(), new() { Condition = condition }]; TableCell? cell = null;
        ReportComponent component;
        if (kind == "cell")
        {
            cell = new() { Text = "正常", ConditionalFormats = rules };
            component = new TableObject { Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [cell] }] };
        }
        else if (kind == "matrix") component = new MatrixObject { DataSourceName = "Rows", RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]",
            ValueExpression = "[Fields.V]", Appearance = new() { Detail = new() { Detail = new() { ConditionalFormats = rules } } } };
        else component = new TextObject { Text = "正常", ConditionalFormats = rules };
        component.Name = "InvalidCondition"; component.Width = 60; component.Height = 15;
        var band = new ReportBand { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 25, Components = [component] };
        page.Bands.Add(band); state.SelectBand(band); Assert.True(await state.ApplyPreviewDataAsync(Payload)); return (state, component, cell);
    }

    /// <summary>七格式中条件返回数字产生原布局类型错误，但问题可定位源规则而非只有全局错误。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateComponentTypeFailure(string format)
    {
        var (state, component, _) = await CreateAsync("component"); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result); Assert.Contains("布尔值", state.ErrorMessage);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.EndsWith("ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(component, state.SelectedComponent); Assert.Null(state.SelectedTableCell);
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>普通源格和矩阵角色保留各自规则路径与选择；字符串真假及null也不能隐式作为bool。</summary>
    [Theory]
    [InlineData("cell", "1")][InlineData("matrix", "1")][InlineData("component", "\"true\"")]
    [InlineData("cell", "null")][InlineData("matrix", "\"false\"")]
    public async Task KnownConditionKindsLocateWithoutTypeCoercion(string kind, string expression)
    {
        var (state, component, cell) = await CreateAsync(kind, expression); Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        string prefix = kind == "cell" ? "行1/列1/" : kind == "matrix" ? "Appearance/Detail/Detail/" : string.Empty;
        Assert.EndsWith(prefix + "ConditionalFormats/2/Condition/运行时表达式", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(component, state.SelectedComponent); Assert.Same(cell, state.SelectedTableCell);
    }

    /// <summary>与条件无关的矩阵几何布局错误保持原边界，不伪造条件导航。</summary>
    [Fact]
    public async Task UnrelatedLayoutFailureDoesNotInventConditionTarget()
    {
        var (state, component, _) = await CreateAsync("matrix"); Assert.IsType<MatrixObject>(component).RowHeaderMinWidth = -1;
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>原bool类型异常实例先交给具体条件观察器，再由外层传播；不重复求值且恢复宿主行源。</summary>
    [Theory]
    [InlineData("component")][InlineData("cell")][InlineData("matrix")]
    public async Task ObserversPreserveOriginalTypeErrorAndSingleEvaluation(string kind)
    {
        var (state, component, cell) = await CreateAsync(kind); ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Outside";
        Exception? observed = null; int count = 0; List<string> calls = [];
        Exception? error = await Record.ExceptionAsync(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context, EvaluateExpression = (expression, _) => { if (expression == "1") count++; return 1; },
            ComponentConditionFailure = (owner, ordinal, failure) =>
            { Assert.Equal("component", kind); Assert.Same(component, owner); Assert.Equal(1, ordinal); observed = failure; calls.Add("condition"); },
            TableCellConditionFailure = (owner, source, ordinal, failure) =>
            { Assert.Equal("cell", kind); Assert.Same(component, owner); Assert.Same(cell, source); Assert.Equal(1, ordinal); observed = failure; calls.Add("condition"); },
            MatrixExpressionFailure = (owner, property, failure) =>
            { Assert.Equal("matrix", kind); Assert.Same(component, owner); Assert.EndsWith("ConditionalFormats/2/Condition", property); observed = failure; calls.Add("condition"); },
            TableCellFailure = (_, _, failure) => { Assert.Same(observed, failure); calls.Add("cell"); },
            ComponentFailure = (_, failure) => { Assert.Same(observed, failure); calls.Add("component"); },
        }));
        Assert.IsType<ReportLayoutException>(error); Assert.Same(observed, error); Assert.Equal(1, count);
        Assert.Equal(kind == "cell" ? new[] { "condition", "cell", "component" } : new[] { "condition", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Outside", context.CurrentDataSourceName);
    }

    /// <summary>求值后取消优先于bool类型检查，不能把已取消的数值返回误报成规则类型失败。</summary>
    [Theory]
    [InlineData("component")][InlineData("cell")][InlineData("matrix")]
    public async Task CancellationWinsBeforeTypeValidation(string kind)
    {
        var (state, _, _) = await CreateAsync(kind); ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        using CancellationTokenSource cancellation = new(); int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context, EvaluateExpression = (expression, _) => { if (expression == "1") cancellation.Cancel(); return 1; },
            ComponentConditionFailure = (_, _, _) => calls++, TableCellConditionFailure = (_, _, _, _) => calls++,
            MatrixExpressionFailure = (_, _, _) => calls++, ComponentFailure = (_, _) => calls++,
        }, cancellation.Token));
        Assert.Equal(0, calls);
    }

    /// <summary>定位类型失败后通过原Setter改为bool，再显式重供合成数据，成功预览清旧问题。</summary>
    [Fact]
    public async Task FixTypeFailureThenPreviewCompletesLoop()
    {
        var (state, component, _) = await CreateAsync("component"); Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code); state.SelectValidationIssue(issue);
        state.SetComponentConditions(component, [new() { Condition = "true", Background = "#00ff00" }]);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code); Assert.True(await state.ApplyPreviewDataAsync(Payload));
        Assert.Contains("#00ff00", await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }
}

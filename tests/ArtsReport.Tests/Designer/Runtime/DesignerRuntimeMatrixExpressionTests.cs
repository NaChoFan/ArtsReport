using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>Matrix逐记录求值定位实际模板属性，不猜动态结果坐标或业务行号。</summary>
public sealed class DesignerRuntimeMatrixExpressionTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";
    private const string Bad = "UnsupportedRuntime(1)";

    private static async Task<(DesignerState State, MatrixObject Matrix)> CreateAsync()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        MatrixObject matrix = new() { Name = "RuntimeMatrix", Width = 80, Height = 20, DataSourceName = "Rows",
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]" };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 30,
            Components = [new ContainerObject { Name = "Box", Width = 100, Height = 25, Components = [matrix] }] });
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":3}]}}"""));
        return (state, matrix);
    }

    /// <summary>七种正式入口都保留ValueExpression位置，选择真实Matrix，保存点不含运行诊断。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateValueProperty(string format)
    {
        var (state, matrix) = await CreateAsync(); matrix.ValueExpression = Bad;
        string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("RuntimeMatrix/ValueExpression/运行时表达式", issue.Path);
        Assert.DoesNotContain(Bad, issue.Message); state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent);
        Assert.Null(state.SelectedTableCell); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>过滤/兼容维度/有效集合按实际生效位置定位，空项不压缩源下标，旧兼容属性不覆盖集合。</summary>
    [Theory]
    [InlineData("FilterExpression")][InlineData("RowExpression")][InlineData("ColumnExpression")]
    [InlineData("RowDimensions/2/Expression")][InlineData("ColumnDimensions/2/Expression")]
    public async Task EffectivePropertyKeepsPhysicalPosition(string property)
    {
        var (state, matrix) = await CreateAsync();
        switch (property)
        {
            case "FilterExpression": matrix.FilterExpression = Bad; break;
            case "RowExpression": matrix.RowExpression = Bad; break;
            case "ColumnExpression": matrix.ColumnExpression = Bad; break;
            case "RowDimensions/2/Expression": matrix.RowExpression = Bad; matrix.RowDimensions = [new(), new() { Expression = Bad }]; break;
            default: matrix.ColumnExpression = Bad; matrix.ColumnDimensions = [new(), new() { Expression = Bad }]; break;
        }
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains("/" + property + "/运行时表达式", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(matrix, state.SelectedComponent);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>Count不求值ValueExpression；有效维度覆盖旧属性，过滤false也不求值任何后续表达式。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task InactiveExpressionsDoNotInventFailure(bool filtered)
    {
        var (state, matrix) = await CreateAsync(); matrix.ValueExpression = Bad; matrix.AggregateKind = MatrixAggregateKind.Count;
        matrix.RowExpression = Bad; matrix.ColumnExpression = Bad;
        matrix.RowDimensions = [new(), new() { Expression = "[Fields.R]" }];
        matrix.ColumnDimensions = [new(), new() { Expression = "[Fields.C]" }];
        if (filtered) { matrix.FilterExpression = "false"; matrix.RowDimensions[1].Expression = Bad; }
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>重复同一维度对象在第二次求值失败时保留第二个物理出现下标，不按引用IndexOf猜位置。</summary>
    [Fact]
    public async Task RepeatedDimensionReportsActualOccurrenceAndOriginalError()
    {
        MatrixDimensionDefinition shared = new() { Expression = "repeat" };
        MatrixObject matrix = new() { Width = 80, Height = 20, DataSourceName = "Rows", RowDimensions = [new(), shared, shared], ColumnExpression = "column", ValueExpression = "value" };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] }] }] };
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()]));
        ReportDataRow outside = new(); context.CurrentRow = outside; context.CurrentDataSourceName = "Host";
        int count = 0; List<string> calls = []; InvalidOperationException original = new("synthetic-only");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context, EvaluateExpression = (_, _) => ++count == 1 ? "ok" : throw original,
            MatrixExpressionFailure = (owner, property, failure) =>
            { Assert.Same(matrix, owner); Assert.Equal("RowDimensions/3/Expression", property); Assert.Same(original, failure); calls.Add("matrix"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
        }));
        Assert.Same(original, error); Assert.Equal(2, count); Assert.Equal(new[] { "matrix", "component" }, calls);
        Assert.Same(outside, context.CurrentRow); Assert.Equal("Host", context.CurrentDataSourceName);
    }

    /// <summary>逐记录表达式取消不发Matrix失败通知，原取消仍传播。</summary>
    [Fact]
    public async Task CancellationDoesNotNotifyMatrixFailure()
    {
        MatrixObject matrix = new() { Width = 80, Height = 20, DataSourceName = "Rows", RowExpression = "row", ColumnExpression = "column" };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] }] }] };
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new()])); int count = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        { ExecutionContext = context, EvaluateExpression = (_, _) => throw new OperationCanceledException(), MatrixExpressionFailure = (_, _, _) => count++ }));
        Assert.Equal(0, count);
    }
}

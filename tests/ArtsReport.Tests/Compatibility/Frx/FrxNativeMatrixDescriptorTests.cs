using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>商业原生Matrix描述符集合与历史扁平结构的共同运行回归，不能以占位文本代替真实聚合。</summary>
public sealed class FrxNativeMatrixDescriptorTests
{
    /// <summary>严格恢复两级行轴、真实聚合和源模板的隔行条件，验证第二个分组的着色与设计基线互不影响。</summary>
    [Fact]
    public async Task UnmodifiedOfficialMatrixSampleRestoresDescriptorsAndAggregates()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-official-matrix-alternate-row.frx");
        await using FileStream input = File.OpenRead(path);
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        FrxReportTemplateSerializer serializer = new();
        var report = await serializer.ReadAsync(input, options);
        var matrix = Assert.Single(report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<MatrixObject>());
        Assert.Equal(2, matrix.RowDimensions.Count);
        Assert.Single(matrix.ColumnDimensions);
        Assert.Contains("Revenue", matrix.ValueExpression);
        Assert.Equal("Segoe UI", matrix.Appearance!.Detail.Detail.FontFamily);
        Assert.Equal("#f5f5f5", matrix.Appearance.Detail.Detail.Background);
        Assert.Equal("#82b482", matrix.Appearance.Headers[0].RowHeaders[0].Background);
        Assert.Equal(20.46 / 3.78, matrix.Appearance.Detail.Height, 8);
        Assert.Empty(options.Diagnostics);
        var stripe = Assert.Single(matrix.Appearance.Detail.Detail.ConditionalFormats);
        Assert.Equal("Matrix1.RowIndex % 2 != 0", stripe.Condition);
        Assert.Equal("#dcdcdc", stripe.Background);
        ReportExecutionContext context = new();
        context.SetTable(new("MatrixDemo", new[] { 2m, 8m, 7m }.Select(value => new ReportDataRow(new Dictionary<string, object?>
            { ["Year"] = 2026, ["Month"] = value == 7 ? 11 : 10, ["Name"] = "Employee", ["Revenue"] = value }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(component => component.SourceName == matrix.Name)).Content);
        Assert.Equal(10d.ToString("C2", System.Globalization.CultureInfo.CurrentCulture), table.Rows[1].Cells[2].Text);
        Assert.Equal(10, table.Rows[1].Cells[2].NumericValue);
        Assert.Equal("#f5f5f5", table.Rows[1].Cells[2].Background);
        Assert.Equal("#dcdcdc", table.Rows[2].Cells.First(cell => cell.NumericValue == 7).Background);
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var restored = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        var copy = Assert.Single(restored.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<MatrixObject>());
        Assert.Equal(stripe.Condition, Assert.Single(copy.Appearance!.Detail.Detail.ConditionalFormats).Condition);
    }

    /// <summary>原生单指标五种聚合在直接和保存重开两条链路都消费宿主数据，而不是忽略Cell.Function。</summary>
    [Theory]
    [InlineData("Sum", 10)] [InlineData("Average", 5)] [InlineData("Min", 2)] [InlineData("Max", 8)] [InlineData("Count", 2)]
    public async Task NativeDescriptorsProduceExpectedAggregate(string function, double expected)
    {
        string xml = Source($"<MatrixCells><Cell Expression=\"[Rows.V]\" Function=\"{function}\" /></MatrixCells>");
        FrxReportTemplateSerializer serializer = new();
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportDocument report = await serializer.ReadAsync(input, options);
        for (int iteration = 0; iteration < 2; iteration++)
        {
            var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
            Assert.Equal(2, matrix.RowDimensions.Count);
            Assert.Equal(ReportSortDirection.Ascending, matrix.RowDimensions[0].SortDirection);
            Assert.Equal(ReportSortDirection.None, matrix.RowDimensions[1].SortDirection);
            Assert.False(matrix.ShowRowTotals);
            Assert.False(matrix.ShowColumnTotals);
            Assert.False(matrix.ShowSubtotals);
            ReportExecutionContext context = new();
            context.SetTable(new("Rows", new[] { 2, 8 }.Select(value => new ReportDataRow(new Dictionary<string, object?>
                { ["R"] = "parent", ["L"] = "child", ["C"] = "column", ["V"] = value }))));
            BasicReportExpressionEvaluator evaluator = new();
            var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
                EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
            var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
            Assert.Equal(expected, table.Rows[1].Cells[2].NumericValue);
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, options);
        }
        Assert.Empty(options.Diagnostics);
    }

    /// <summary>未映射的原生能力返回对象路径和行号，严格模式拒绝有损结果而不伪称完整兼容。</summary>
    [Theory]
    [InlineData("<MatrixCells><Cell Expression='1'/><Cell Expression='2'/></MatrixCells>", "FRX_MATRIX_MULTIPLE_MEASURES_UNSUPPORTED")]
    [InlineData("<MatrixCells><Cell Expression='1'/></MatrixCells><TableColumn Name='Prototype' Width='60'/>", "FRX_MATRIX_TEMPLATE_UNSUPPORTED")]
    [InlineData("<MatrixCells><Cell Expression='1' Percent='ColumnTotal'/></MatrixCells>", "FRX_MATRIX_PERCENT_UNSUPPORTED")]
    [InlineData("<MatrixCells><Cell Expression='1' Function='Custom'/></MatrixCells>", "FRX_MATRIX_AGGREGATE_UNSUPPORTED")]
    public async Task UnsupportedNativeContentIsVisibleAndStrictlyRejected(string content, string code)
    {
        string xml = Source(content);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportLoadOptions options = new();
        FrxReportTemplateSerializer serializer = new();
        await serializer.ReadAsync(input, options);
        var diagnostic = Assert.Single(options.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Contains("MatrixObject[Native]", diagnostic.Path);
        Assert.True(diagnostic.Line > 0);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>原生内层Totals默认开启父级小计；总计前置不能静默按后置处理。</summary>
    [Fact]
    public async Task NativeHeaderTotalsAndUnsupportedBehaviorAreDiagnosed()
    {
        string xml = Source("<MatrixCells><Cell Expression='1'/></MatrixCells>")
            .Replace("Sort=\"None\" Totals=\"false\"", "Sort=\"None\" TotalsFirst=\"true\"");
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportLoadOptions options = new();
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.True(Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]).ShowSubtotals);
        Assert.Equal("FRX_MATRIX_HEADER_BEHAVIOR_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
    }

    /// <summary>用官方描述符节点结构构造最小回归模板，不复制商业表格样式或将它冒称官方完整样本。</summary>
    private static string Source(string cells) => $$"""
        <Report><ReportPage Name="Page1"><ReportTitleBand Name="Title" Height="30.24">
          <MatrixObject Name="Native" DataSource="Rows" Width="226.8" Height="30.24" ArtsReport.ExcelNumberFormat="0">
            <MatrixRows><Header Expression="[Rows.R]" Totals="false"/><Header Expression="[Rows.L]" Sort="None" Totals="false"/></MatrixRows>
            <MatrixColumns><Header Expression="[Rows.C]" Totals="false"/></MatrixColumns>
            {{cells}}
          </MatrixObject>
        </ReportTitleBand></ReportPage></Report>
        """;
}

using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Scripting;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Text;

/// <summary>原生Highlight位置、真实聚合、Apply标记及异常作用域门禁。</summary>
public sealed class NativeHighlightTests
{
    /// <summary>三格式保持条件及部分样式，按实际两行两列求值，ApplyFont=false不改变模板字体。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeMatrixHighlightsUseActualPositionsAndAggregate(TemplateFormat format)
    {
        var report = await Read();
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var context = Context(); var previousFrame = context.CurrentMatrixCell; var previousRow = context.CurrentRow;
        var previousGroup = context.CurrentGroupRows;
        var layout = await Layout(report, context);
        var table = Table(layout);
        Assert.Equal("#112233", table.Rows[1].Cells[1].Background);
        Assert.Equal("#dcdcdc", table.Rows[2].Cells[1].Background);
        Assert.Equal("#dcdcdc", table.Rows[2].Cells[2].Background);
        Assert.Equal("Segoe UI", table.Rows[1].Cells[1].FontFamily); Assert.True(table.Rows[1].Cells[1].Bold);
        Assert.Equal("Calibri", table.Rows[2].Cells[1].FontFamily); Assert.False(table.Rows[2].Cells[1].Bold); Assert.True(table.Rows[2].Cells[1].Italic);
        Assert.Equal("#ff0000", table.Rows[2].Cells[1].Foreground); Assert.Null(table.Rows[2].Cells[2].Foreground);
        Assert.Equal(3, table.Rows[2].Cells[1].NumericValue);
        Assert.Same(previousFrame, context.CurrentMatrixCell); Assert.Same(previousRow, context.CurrentRow); Assert.Same(previousGroup, context.CurrentGroupRows); Assert.Equal("Host", context.CurrentDataSourceName);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("#dcdcdc", html); Assert.Contains("Calibri", html);
        XlsxSchemaValidationTests.AssertValid((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
    }

    /// <summary>异常、非布尔或取消不能泄露当前位置/宿主记录，取消保持原令牌。</summary>
    [Theory]
    [InlineData("throw")] [InlineData("badbool")] [InlineData("cancel")]
    public async Task FailedConditionRestoresOuterContext(string mode)
    {
        var report = await Read(); var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrix.Appearance!.Detail.Detail.ConditionalFormats = [new() { Condition = "test-condition", Background = "#ffffff" }];
        var context = Context(); var previousFrame = context.CurrentMatrixCell; var previousRow = context.CurrentRow; var previousGroup = context.CurrentGroupRows;
        using CancellationTokenSource cancellation = new(); BasicReportExpressionEvaluator evaluator = new();
        Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context, EvaluateExpression = (expression, execution) =>
            {
                if (expression != "test-condition") return evaluator.Evaluate(expression, new() { ExecutionContext = execution });
                Assert.Null(execution.CurrentRow); Assert.Null(execution.CurrentGroupRows); Assert.Equal("Rows", execution.CurrentDataSourceName);
                if (mode == "throw") throw new InvalidOperationException("test-condition-failure");
                if (mode == "cancel") { cancellation.Cancel(); return true; }
                return "not-a-bool";
            }
        }, cancellation.Token));
        if (mode == "cancel") Assert.Equal(cancellation.Token, Assert.IsAssignableFrom<OperationCanceledException>(exception).CancellationToken);
        Assert.Same(previousFrame, context.CurrentMatrixCell); Assert.Same(previousRow, context.CurrentRow); Assert.Same(previousGroup, context.CurrentGroupRows); Assert.Equal("Host", context.CurrentDataSourceName);
    }

    /// <summary>总计参与正文位置编号，未设置Excel格式也能以原始聚合触发条件。</summary>
    [Fact]
    public async Task GrandTotalHighlightUsesRawAggregateWithoutExcelFormat()
    {
        var report = await Read(); var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrix.ShowRowTotals = true; matrix.ShowColumnTotals = true;
        matrix.Appearance!.Total = new() { Total = new() { ConditionalFormats = [new() { Condition = "NativeCurrency.RowIndex == 2 && NativeCurrency.ColumnIndex == 2 && NativeCurrency.AggregateValue == 10", Background = "#ff00ff" }] } };
        var cell = Table(await Layout(report, Context())).Rows[^1].Cells[^1];
        Assert.Equal("#ff00ff", cell.Background); Assert.Null(cell.NumericValue); Assert.Equal("10", cell.Text);
    }

    /// <summary>未实现的表头/标题上下文、隐藏和未知行为仍严格拒绝，不以能解析条件冒称全部支持。</summary>
    [Theory]
    [InlineData("header")] [InlineData("title")] [InlineData("visible")] [InlineData("unknown")]
    [InlineData("Underline")] [InlineData("Strikeout")] [InlineData("duplicate")]
    public async Task UnsupportedHighlightsRemainDiagnosed(string feature)
    {
        var source = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-highlight.frx"));
        var matrix = source.Descendants("MatrixObject").Single(); var highlight = matrix.Elements("TableRow").Last().Elements("TableCell").Last().Element("Highlight")!;
        if (feature == "header") matrix.Elements("TableRow").First().Elements("TableCell").Last().Add(new XElement(highlight));
        else if (feature == "title") matrix.Elements("TableRow").Last().Elements("TableCell").First().Add(new XElement(highlight));
        else if (feature == "duplicate") highlight.Parent!.Add(new XElement(highlight));
        else if (feature is "Underline" or "Strikeout")
        {
            highlight.Elements("Condition").First().SetAttributeValue("ApplyFont", true);
            highlight.Elements("Condition").First().SetAttributeValue("Font", $"Arial, 10pt, style={feature}");
        }
        else highlight.Elements("Condition").First().SetAttributeValue(feature == "visible" ? "Visible" : "UnknownBehavior", false);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source.ToString())); ReportLoadOptions options = new(); FrxReportTemplateSerializer serializer = new();
        await serializer.ReadAsync(input, options); Assert.Equal("FRX_MATRIX_TEMPLATE_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
        input.Position = 0; await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>普通表格复用相同条件覆盖入口，条件必须读取实际DataBand字段，不借用Matrix位置。</summary>
    [Fact]
    public async Task OrdinaryTableHighlightUsesActualDataBandRow()
    {
        string xml = "<Report><ReportPage Name='Page'><DataBand Name='Data' DataSource='Rows' Height='60'><TableObject Name='Table' Width='200' Height='40'><TableColumn Width='200'/><TableRow Height='40'><TableCell Text='[Rows.V]'><Highlight><Condition Expression='[Rows.V] &gt; 2' Fill.Color='Gainsboro' ApplyFill='true' ApplyTextFill='false'/></Highlight></TableCell></TableRow></TableObject></DataBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        ReportExecutionContext context = new(); context.SetTable(new("Rows", new[] { 1, 3 }.Select(value => new ReportDataRow(new Dictionary<string, object?> { ["V"] = value }))));
        var layout = await Layout(report, context);
        var tables = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<TableLayoutContent>(component.Content)).ToArray();
        Assert.Equal(2, tables.Length); Assert.Null(tables[0].Rows[0].Cells[0].Background); Assert.Equal("#dcdcdc", tables[1].Rows[0].Cells[0].Background);
        Assert.Equal("1", tables[0].Rows[0].Cells[0].Text); Assert.Equal("3", tables[1].Rows[0].Cells[0].Text);
    }

    /// <summary>官方原式余数可求值；其他对象及字符串中的同名字段不能替换为当前位置。</summary>
    [Fact]
    public void PositionExpressionDoesNotRewriteQuotedNames()
    {
        BasicReportExpressionEvaluator evaluator = new(); var context = Context();
        context.CurrentMatrixCell = new() { Name = "Matrix1", RowIndex = 3, ColumnIndex = 2, AggregateValue = 7 };
        ExpressionEvaluationOptions options = new() { ExecutionContext = context };
        Assert.Equal(true, evaluator.Evaluate("Matrix1.RowIndex % 2 != 0", options));
        Assert.Equal(true, evaluator.Evaluate("Matrix1.ColumnIndex == 2 && Matrix1.AggregateValue >= 7", options));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("Other.RowIndex", options));
        Assert.Equal("Matrix1.RowIndex!", evaluator.Evaluate("'Matrix1.RowIndex' + '!'", options));
    }

    /// <summary>最小原生样本动态补条件，保留固定尺寸模板，不冒称商业完整样本。</summary>
    private static async Task<ReportDocument> Read()
    {
        var source = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-highlight.frx"));
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source.ToString()));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
    /// <summary>四条记录形成两行两列，宿主上下文必须完全恢复。</summary>
    private static ReportExecutionContext Context()
    {
        ReportExecutionContext context = new() { CurrentDataSourceName = "Host", CurrentRow = new(new Dictionary<string, object?> { ["V"] = 999 }), CurrentGroupRows = [], CurrentMatrixCell = new() { Name = "Outer", AggregateValue = 999 } };
        context.SetTable(new("Rows", Enumerable.Range(0, 4).Select(index => new ReportDataRow(new Dictionary<string, object?> { ["R"] = index / 2, ["C"] = index % 2, ["V"] = index + 1 })))); return context;
    }
    /// <summary>通过生产布局与统一表达式求值器生成实际结果。</summary>
    private static Task<ReportLayoutDocument> Layout(ReportDocument report, ReportExecutionContext context) { BasicReportExpressionEvaluator evaluator = new(); return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) }); }
    /// <summary>提取唯一Matrix布局，不在测试中构造样式结果。</summary>
    private static TableLayoutContent Table(ReportLayoutDocument layout) => Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
}

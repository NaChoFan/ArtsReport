using ArtsReport.Tests.Export.Excel;
using System.Globalization;
using System.Xml.Linq;
using System.IO.Compression;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Matrices;

/// <summary>官方Highlight完整快照的严格导入、原生标题树/聚合/阈值与实际XLSX回归，不删模板节点。</summary>
public sealed class OfficialMatrixHighlightRegressionTests
{
    /// <summary>完整原生模板的行头跨度由分组树重算，严格导入不再误报此明确支持的语义。</summary>
    [Fact]
    public async Task FullOfficialTemplateKeepsItsCompatibilityBoundary()
    {
        using var input = Open();
        var xml = XDocument.Load(input);
        Assert.Contains(xml.Descendants("TableCell"), cell => (string?)cell.Attribute("RowSpan") == "2");
        Assert.Contains(xml.Descendants("TableCell"), cell => (string?)cell.Attribute("ColSpan") == "2");
        Assert.Equal(16, xml.Descendants("TableCell").Count());
        input.Position = 0;
        ReportLoadOptions options = new();
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        var matrix = Matrix(report);
        Assert.Equal(2, matrix.RowDimensions.Count); Assert.Single(matrix.ColumnDimensions);
        Assert.True(matrix.UseNativeRowHeaders); Assert.True(matrix.MergeRowHeaders);
        Assert.Equal("[Fields.Revenue]", matrix.ValueExpression);
        var rule = Assert.Single(matrix.Appearance!.Detail.Detail.ConditionalFormats);
        Assert.Equal("Value > 3000", rule.Condition); Assert.Equal("#c8a078", rule.Background); Assert.Equal("#000000", rule.Foreground);
        Assert.Null(rule.FontFamily); Assert.Null(rule.FontSize); // 原生ApplyFont默认false，不擅自应用Condition.Font。
        Assert.NotNull(matrix.ColumnSizes); Assert.Equal(115.56 / 3.78, matrix.ColumnSizes!.Detail.Width, 6);
        Assert.DoesNotContain(options.Diagnostics, diagnostic => diagnostic.Code == "FRX_MATRIX_TEMPLATE_UNSUPPORTED");
        input.Position = 0;
        var strict = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        Assert.True(Matrix(strict).UseNativeRowHeaders);
    }

    /// <summary>两笔2000聚合成4000后才应用Value阈值，3000不命中；三模板保存后输出与原始数值不变。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task AggregateHighlightSurvivesThreeFormatsAndExcel(TemplateFormat format)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            using var input = Open(); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
            IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
            using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
            report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
            Assert.True(Matrix(report).UseNativeRowHeaders); Assert.True(Matrix(report).MergeRowHeaders);
            ReportExecutionContext context = new();
            context.SetTable(new("MatrixDemo", new[] { Row(1, 2000m), Row(1, 2000m), Row(2, 3000m) }));
            BasicReportExpressionEvaluator evaluator = new();
            var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
            var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(component => component.SourceName == "Matrix1")).Content);
            var high = Assert.Single(table.Rows.SelectMany(row => row.Cells).Where(cell => cell.Text == "$4,000.00" && cell.Background == "#c8a078"));
            Assert.Equal(4000, high.NumericValue); Assert.Equal("Segoe UI", high.FontFamily); Assert.Equal(9, high.FontSize);
            Assert.Contains(table.Rows.SelectMany(row => row.Cells), cell => cell.NumericValue == 3000 && cell.Background == "#f5f5f5");
            Assert.Equal(2, table.Rows[^1].Cells[0].ColumnSpan);
            Assert.Equal("Total", table.Rows[^1].Cells[0].Text);
            Assert.Equal(5, table.Rows.Count);
            Assert.Equal("2026", table.Rows[1].Cells[0].Text);
            Assert.Equal(3, table.Rows[1].Cells[0].RowSpan); // 两个月明细加所属内层汇总，而非模板固定的2。
            Assert.Equal("2", table.Rows[2].Cells[0].Text);
            Assert.Equal("Total", table.Rows[3].Cells[0].Text); // 被父RowSpan覆盖的Year格删除，Month列才是汇总标题。
            Assert.Contains(table.Rows[3].Cells, cell => cell.NumericValue == 7000);
            var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
            XlsxSchemaValidationTests.AssertValid(result.Content);
            using ZipArchive zip = new(new MemoryStream(result.Content));
            using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var sheet = XDocument.Load(sheetStream);
            using var stylesStream = zip.GetEntry("xl/styles.xml")!.Open(); var styles = XDocument.Load(stylesStream);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var fills = styles.Root!.Element(ns + "fills")!.Elements(ns + "fill").ToArray();
            var formats = styles.Root!.Element(ns + "cellXfs")!.Elements(ns + "xf").ToArray();
            Assert.Contains(sheet.Descendants(ns + "c"), cell => cell.Element(ns + "v")?.Value == "4000" && cell.Attribute("s") is not null &&
                fills[(int)formats[(int)cell.Attribute("s")!].Attribute("fillId")!].Descendants(ns + "fgColor").Any(color => (string?)color.Attribute("rgb") == "FFC8A078"));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>修改内存副本验证模板行头跨度不是运行行数；SplitRows重复父标题但保留原生汇总列位置。</summary>
    [Theory]
    [InlineData(1, false)] [InlineData(2, false)] [InlineData(7, false)] [InlineData(2, true)]
    public async Task NativePrototypeSpanAndSplitRowsFollowRuntimeTree(int prototypeSpan, bool split)
    {
        using var input = Open(); var xml = XDocument.Load(input);
        var source = Assert.Single(xml.Descendants("MatrixObject"));
        source.SetAttributeValue("SplitRows", split);
        source.Elements("TableRow").ElementAt(1).Elements("TableCell").First().SetAttributeValue("RowSpan", prototypeSpan);
        using MemoryStream modified = new(System.Text.Encoding.UTF8.GetBytes(xml.ToString()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(modified, new() { RejectUnsupportedContent = true });
        var matrix = Matrix(report); Assert.True(matrix.UseNativeRowHeaders); Assert.Equal(!split, matrix.MergeRowHeaders);
        ReportExecutionContext context = new(); context.SetTable(new("MatrixDemo", new[] { Row(1, 10m), Row(2, 20m) }));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(component => component.SourceName == "Matrix1")).Content);
        Assert.Equal(split ? 1 : 3, table.Rows[1].Cells[0].RowSpan);
        Assert.Equal("Total", table.Rows[3].Cells[split ? 1 : 0].Text);
        if (split) Assert.Equal("2026", table.Rows[2].Cells[0].Text);
        else Assert.Equal("2", table.Rows[2].Cells[0].Text);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    /// <summary>角区/数值跨行、非总计行头跨列及非法跨度仍有定位诊断，不能以原生模式放开全部跨度。</summary>
    [Theory]
    [InlineData(0, 0, "RowSpan", 0)] [InlineData(1, 2, "RowSpan", 2)]
    [InlineData(1, 0, "ColSpan", 2)] [InlineData(1, 0, "RowSpan", 0)]
    public async Task UnsupportedNativeSpanStillHasStrictDiagnostic(int row, int column, string attribute, int span)
    {
        using var input = Open(); var xml = XDocument.Load(input);
        Assert.Single(xml.Descendants("MatrixObject")).Elements("TableRow").ElementAt(row).Elements("TableCell").ElementAt(column).SetAttributeValue(attribute, span);
        using MemoryStream modified = new(System.Text.Encoding.UTF8.GetBytes(xml.ToString()));
        ReportLoadOptions options = new(); await new FrxReportTemplateSerializer().ReadAsync(modified, options);
        Assert.Contains(options.Diagnostics, item => item.Code == "FRX_MATRIX_TEMPLATE_UNSUPPORTED" && item.Line > 0);
        modified.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(modified, new() { RejectUnsupportedContent = true }));
    }

    private static FileStream Open() => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-official-highlight.frx"));
    private static MatrixObject Matrix(ReportDocument report) => Assert.Single(report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<MatrixObject>());
    private static ReportDataRow Row(int month, decimal revenue) => new(new Dictionary<string, object?> { ["Year"] = 2026, ["Month"] = month, ["Name"] = "Employee", ["Revenue"] = revenue });
}

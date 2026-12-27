using ArtsReport.Tests.Export.Excel;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Matrices;

/// <summary>原生二维角区、跨度截断、一次求值及横纵分页后的XLSX位置。</summary>
public sealed class MatrixNativeCornerTests
{
    /// <summary>三格式保存字面量和2x2角区；横向片及纵页重复角区，不把数值错移到角区列。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json, false)] [InlineData(TemplateFormat.Xml, false)] [InlineData(TemplateFormat.Frx, false)]
    [InlineData(TemplateFormat.Json, true)] [InlineData(TemplateFormat.Xml, true)] [InlineData(TemplateFormat.Frx, true)]
    public async Task CornerRoundTripsAndRepeatsOnAllPages(TemplateFormat format, bool horizontal)
    {
        var report = await Load(); var matrix = Matrix(report); Assert.True(matrix.UseNativeCorner);
        matrix.HorizontalPagination = horizontal; if (horizontal) report.Pages[0].Settings.Width = 50;
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true }); matrix = Matrix(report);
        int hiddenCalls = 0; var layout = await Layout(report, expression => { if (expression.Contains("Hidden", StringComparison.Ordinal)) hiddenCalls++; });
        Assert.Equal(1, hiddenCalls); Assert.Equal(horizontal ? 4 : 2, layout.Pages.Count);
        foreach (var page in layout.Pages)
        {
            var table = Table(page); var corner = table.Rows[0].Cells[0];
            Assert.Equal("corner [Rows.P]", corner.Text); Assert.Equal(2, corner.ColumnSpan); Assert.Equal(2, corner.RowSpan); Assert.Equal("#0a141e", corner.Background);
            Assert.Equal(horizontal ? 1 : 2, table.Rows[1].Cells.Count);
            Assert.All(page.Bands, band => Assert.True(band.Bounds.Bottom <= 28 + .000001));
        }
        Assert.Equal(new[] { 1d, 2d, 3d, 4d }, layout.Pages.SelectMany(page => Table(page).Rows.Skip(2)).SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        Assert.Equal("hidden", matrix.Appearance!.Headers[0].RowHeaders[1].Text); // 覆盖模板不删，不再次求值。
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
        using ZipArchive zip = new(new MemoryStream(output.Content)); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (var entry in zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var stream = entry.Open(); var sheet = XDocument.Load(stream);
            Assert.Contains(sheet.Descendants(ns + "mergeCell"), cell => (string?)cell.Attribute("ref") == "B2:C3"); // A列保留物理左边距。
        }
    }

    /// <summary>大于角区的跨度按原生规则截断，显式混合表达式只在生成角区时求值一次，不因分页重算。</summary>
    [Fact]
    public async Task OversizedSpansClipAndVisibleExpressionEvaluatesOnce()
    {
        var report = await Load(); var corner = Matrix(report).Appearance!.Headers[0].RowHeaders[0];
        corner.ColumnSpan = 99; corner.RowSpan = 99; corner.AllowExpressions = true; corner.Text = "Title [Parameters.Caption]";
        int calls = 0; var layout = await Layout(report, expression => { if (expression.Contains("Caption", StringComparison.Ordinal)) calls++; });
        Assert.Equal(1, calls);
        Assert.All(layout.Pages, page => { var cell = Table(page).Rows[0].Cells[0]; Assert.Equal("Title caption", cell.Text); Assert.Equal(2, cell.RowSpan); Assert.Equal(2, cell.ColumnSpan); });
        Assert.Equal(99, corner.ColumnSpan); Assert.Equal(99, corner.RowSpan);
    }

    /// <summary>关闭二维角区仍在末层显示旧维度标题；新布局模式不能改变已有产品默认值。</summary>
    [Fact]
    public async Task DisabledCornerModeKeepsOldDimensionTitles()
    {
        var report = await Load(); Matrix(report).UseNativeCorner = false;
        var layout = await Layout(report, _ => { }); var table = Table(layout.Pages[0]);
        Assert.Equal(string.Empty, table.Rows[0].Cells[0].Text); Assert.Equal(1, table.Rows[0].Cells[0].RowSpan);
        Assert.Equal("corner [Rows.P]", table.Rows[1].Cells[0].Text);
    }

    /// <summary>原生文件的99跨度也严格导入后截断；显式关闭角区模式仍诊断无法解释的模板跨度。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task NativeOversizeSpanRequiresExplicitCornerSemantics(bool enabled)
    {
        var xml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
        var source = Assert.Single(xml.Descendants("MatrixObject")); source.SetAttributeValue("ArtsReport.NativeCorner", enabled);
        var first = source.Elements("TableRow").First().Elements("TableCell").First(); first.SetAttributeValue("ColSpan", 99); first.SetAttributeValue("RowSpan", 99);
        using MemoryStream input = new(System.Text.Encoding.UTF8.GetBytes(xml.ToString()));
        if (!enabled)
        {
            await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
            return;
        }
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var layout = await Layout(report, _ => { });
        Assert.All(layout.Pages, page => { var cell = Table(page).Rows[0].Cells[0]; Assert.Equal(2, cell.ColumnSpan); Assert.Equal(2, cell.RowSpan); });
    }

    private static MatrixObject Matrix(ReportDocument report) => Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
    private static TableLayoutContent Table(ReportLayoutPage page) => Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components)).Content);
    private static async Task<ReportDocument> Load()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
    private static Task<ReportLayoutDocument> Layout(ReportDocument report, Action<string> observe)
    {
        ReportExecutionContext context = new(); List<ReportDataRow> rows = []; int value = 0;
        foreach (string leaf in new[] { "leaf1", "leaf2" }) foreach (string column in new[] { "x", "y" })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = "p", ["Q"] = leaf, ["C1"] = "X", ["C2"] = column, ["V"] = ++value }));
        context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) =>
        {
            observe(expression); return expression.Contains("Caption", StringComparison.Ordinal) ? "caption" : evaluator.Evaluate(expression, new() { ExecutionContext = execution });
        } });
    }
}

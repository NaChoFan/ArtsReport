using ArtsReport.Tests.Export.Excel;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Matrices;

/// <summary>三层原生列标题树的横纵跨度、模板保存与实际XLSX坐标回归。</summary>
public sealed class MatrixNativeColumnHeaderTests
{
    /// <summary>三格式保存原生模式；完整/横向片的纵页重复全部表头，数值不被覆盖占位错移。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json, false)] [InlineData(TemplateFormat.Xml, false)] [InlineData(TemplateFormat.Frx, false)]
    [InlineData(TemplateFormat.Json, true)] [InlineData(TemplateFormat.Xml, true)] [InlineData(TemplateFormat.Frx, true)]
    public async Task ThreeLevelTreeSurvivesRoundTripAndBothPageDirections(TemplateFormat format, bool horizontal)
    {
        var (report, options) = Source(horizontal);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        Assert.True(Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]).UseNativeColumnHeaders);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(horizontal ? 8 : 2, layout.Pages.Count);
        var tables = layout.Pages.Select(page => Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components)).Content)).ToArray();
        Assert.All(tables, table => { Assert.Equal(3, table.HeaderRowCount); Assert.True(table.Rows.Count > 3); });
        var expected = Enumerable.Range(0, 3).SelectMany(row =>
        {
            double first = row * 4 + 1;
            double sum = first * 4 + 6;
            return new[] { first, first + 1, first * 2 + 1, first + 2, first + 3, first * 2 + 5, sum, sum };
        }).Order().ToArray();
        Assert.Equal(expected, tables.SelectMany(table => table.Rows.Skip(3)).SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        foreach (var page in layout.Pages) Assert.All(page.Bands, band => Assert.True(band.Bounds.Bottom <= 40 + .000001));
        if (!horizontal)
        {
            foreach (var table in tables)
            {
                Assert.Equal("A", table.Rows[0].Cells[1].Text); Assert.Equal(7, table.Rows[0].Cells[1].ColumnSpan);
                var grand = table.Rows[0].Cells[2]; Assert.Equal("All", grand.Text); Assert.Equal(3, grand.RowSpan);
                Assert.Equal("#123456", grand.Foreground);
                Assert.Equal(3, table.Rows[1].Cells[1].ColumnSpan); Assert.Equal(3, table.Rows[1].Cells[2].ColumnSpan);
                var parent = table.Rows[1].Cells[3]; Assert.Equal("Parent total", parent.Text); Assert.Equal(2, parent.RowSpan);
                Assert.Equal("#ddeeff", parent.Background);
                Assert.Equal(7, table.Rows[2].Cells.Count); // 角区+六个叶/子汇总，父汇总和总计被上方覆盖。
            }
        }
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
        using ZipArchive zip = new(new MemoryStream(output.Content));
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        int values = 0;
        foreach (var sheet in zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var stream = sheet.Open(); var xml = XDocument.Load(stream);
            values += xml.Descendants(ns + "c").Count(cell => cell.Element(ns + "v") is not null);
            if (!horizontal)
            {
                var merges = xml.Descendants(ns + "mergeCell").Select(cell => (string?)cell.Attribute("ref"));
                foreach (string range in new[] { "C2:I2", "J2:J4", "C3:E3", "F3:H3", "I3:I4" }) Assert.Contains(range, merges);
            }
        }
        Assert.Equal(24, values);
    }

    /// <summary>默认关闭原生模式仍采用旧小计断开父标题及末层总计文字，不改变历史产品模板。</summary>
    [Fact]
    public async Task DisabledNativeModeKeepsExistingHeaderLayout()
    {
        var (report, options) = Source(false);
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]); matrix.UseNativeColumnHeaders = false;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components)).Content);
        Assert.All(table.Rows.Take(3).SelectMany(row => row.Cells), cell => Assert.Equal(1, cell.RowSpan));
        Assert.Contains(table.Rows[0].Cells, cell => cell.Text == "A 小计");
        Assert.Equal(matrix.TotalText, table.Rows[2].Cells[^1].Text);
    }

    /// <summary>固定原生模板严格导入，设计跨度4/3按实际父组7/3重算，汇总RowSpan按真实层级保存。</summary>
    [Fact]
    public async Task NativeFixtureUsesTreeRatherThanDesignSpan()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-column-header-tree.frx"));
        ReportLoadOptions load = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, load); Assert.Empty(load.Diagnostics);
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]); Assert.True(matrix.UseNativeColumnHeaders);
        var (_, options) = Source(false);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(2, layout.Pages.Count);
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components)).Content);
        Assert.Equal(7, table.Rows[0].Cells[1].ColumnSpan); Assert.Equal(3, table.Rows[0].Cells[2].RowSpan);
        Assert.Equal(2, table.Rows[1].Cells[3].RowSpan); Assert.Equal("Parent total", table.Rows[1].Cells[3].Text);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    /// <summary>普通列标题的RowSpan、错误总计层和正文/角区跨列仍不能被原生模式静默忽略。</summary>
    [Theory]
    [InlineData(0, 1, "RowSpan", 2)] [InlineData(0, 3, "RowSpan", 2)]
    [InlineData(1, 3, "RowSpan", 0)] [InlineData(3, 1, "ColSpan", 2)] [InlineData(0, 0, "ColSpan", 0)]
    public async Task InvalidNativeColumnSpanKeepsStrictDiagnostics(int row, int column, string attribute, int span)
    {
        var xml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-column-header-tree.frx"));
        Assert.Single(xml.Descendants("MatrixObject")).Elements("TableRow").ElementAt(row).Elements("TableCell").ElementAt(column).SetAttributeValue(attribute, span);
        using MemoryStream input = new(System.Text.Encoding.UTF8.GetBytes(xml.ToString()));
        ReportLoadOptions options = new(); await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Contains(options.Diagnostics, item => item.Code == "FRX_MATRIX_TEMPLATE_UNSUPPORTED" && item.Line > 0);
        input.Position = 0; await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>无父级行合并也必须能放下三层表头和一行；页眉/页脚/前置组件及横向片不能绕过容量诊断。</summary>
    [Theory]
    [InlineData(false, false, false)] [InlineData(true, false, false)]
    [InlineData(false, true, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public async Task TooSmallMatrixPageFailsWithoutRowHeaderMerges(bool horizontal, bool decorated, bool leading)
    {
        var (report, options) = Source(horizontal); report.Pages[0].Settings.Height = 40;
        if (decorated)
        {
            report.Pages[0].Settings.Height += 12;
            report.Pages[0].Bands.Insert(0, new() { Kind = ReportBandKind.PageHeader, Height = 6 });
            report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageFooter, Height = 6 });
        }
        if (leading)
        {
            report.Pages[0].Settings.Height = 44;
            var band = report.Pages[0].Bands[0]; band.Components[0].Top = 6;
            band.Components.Insert(0, new TextObject { Name = "Before", Height = 6, Width = 10, Text = "before" });
        }
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, options));
        Assert.Contains("放不下完整表头及至少一行明细", error.Message, StringComparison.Ordinal);
    }

    /// <summary>精确可容纳表头+一行的边界可正常分页，前一段正文只影响首段，不应造成空白死循环。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ExactMinimumHeightStillProducesValidPages(bool horizontal)
    {
        var (report, options) = Source(horizontal); report.Pages[0].Settings.Height = 44;
        report.Pages[0].Bands.Insert(0, new() { Kind = ReportBandKind.ReportTitle, Height = 6 });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var pages = layout.Pages.Where(page => page.Bands.SelectMany(band => band.Components).Any()).ToArray();
        Assert.Equal(horizontal ? 12 : 3, pages.Length);
        foreach (var page in pages)
        {
            var table = Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components)).Content);
            Assert.Equal(4, table.Rows.Count); Assert.Equal(3, table.HeaderRowCount);
            Assert.All(page.Bands.Where(band => band.Components.Count > 0), band => Assert.True(band.Bounds.Bottom <= 34 + .000001));
        }
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    private static (ReportDocument Report, ReportLayoutOptions Options) Source(bool horizontal)
    {
        MatrixObject matrix = new() { Name = "M", Width = 90, Height = 10, DataSourceName = "Rows", RowExpression = "[Fields.R]", ValueExpression = "[Fields.V]", ExcelNumberFormat = "0",
            ColumnDimensions = [new() { Expression = "[Fields.P]" }, new() { Expression = "[Fields.Q]" }, new() { Expression = "[Fields.L]" }],
            UseNativeColumnHeaders = true, ShowColumnSubtotals = true, ShowColumnTotals = false, ShowRowTotals = true, HorizontalPagination = horizontal,
            ColumnSizes = new() { RowHeaders = [new() { Width = 10 }], Detail = new() { Width = 10 }, Subtotals = [new() { Width = 10 }, new() { Width = 10 }], Total = new() { Width = 10 } },
            Appearance = new() { Detail = new() { Height = 6 }, Headers = [new() { Height = 6, Total = new() { Text = "All", RowSpan = 3, Foreground = "#123456" } },
                new() { Height = 6, Subtotals = [new() { Text = "Parent total", RowSpan = 2, Background = "#ddeeff" }] }, new() { Height = 6, Subtotals = [new(), new() { Text = "Child total" }] }] } };
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = horizontal ? 55 : 120, Height = 50 }, Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 10, Components = [matrix] }] }] };
        List<ReportDataRow> rows = []; int value = 0;
        for (int row = 0; row < 3; row++) foreach (string child in new[] { "x", "y" }) foreach (string leaf in new[] { "leaf1", "leaf2" })
            rows.Add(new(new Dictionary<string, object?> { ["R"] = $"row{row}", ["P"] = "A", ["Q"] = child, ["L"] = leaf, ["V"] = ++value }));
        ReportExecutionContext context = new(); context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        return (report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
}

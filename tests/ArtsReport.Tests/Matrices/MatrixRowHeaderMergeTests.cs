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

/// <summary>Matrix父级路径纵向合并、模板往返与横向分页保持逻辑列位置的回归。</summary>
public sealed class MatrixRowHeaderMergeTests
{
    /// <summary>同名子层不能跨父层合并，叶级原文和数值不删；关闭开关保留历史重复标题。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ParentPathsMergeWithoutLosingLeafOrValues(bool enabled)
    {
        var (report, matrix, options) = Source(); matrix.MergeRowHeaders = enabled;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var table = Table(layout.Pages[0]);
        Assert.Equal(5, table.ResolveColumnWidths(60).Count);
        Assert.Equal(Enumerable.Range(1, 8).Select(value => (double)value), table.Rows.SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value));
        Assert.Equal(enabled ? 4 : 0, table.Rows.SelectMany(row => row.Cells).Count(cell => cell.RowSpan == 2));
        Assert.Equal(enabled ? 3 : 5, table.Rows[2].Cells.Count); // 覆盖的两格移除，叶级仍为逻辑第3列。
        Assert.Equal("leaf2", table.Rows[2].Cells[enabled ? 0 : 2].Text);
        if (enabled) Assert.Equal(new[] { "A", "same", "B", "same" }, table.Rows.SelectMany(row => row.Cells).Where(cell => cell.RowSpan == 2).Select(cell => cell.Text));
    }

    /// <summary>JSON/XML及显式产品FRX扩展保存开关；内部路径元数据不写入模板。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task SaveAndExcelKeepVerticalMerges(TemplateFormat format)
    {
        var (report, matrix, options) = Source(); matrix.MergeRowHeaders = true;
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        Assert.True(Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]).MergeRowHeaders);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var exported = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(exported.Content);
        using ZipArchive zip = new(new MemoryStream(exported.Content));
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var xml = XDocument.Load(sheet);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var merges = xml.Descendants(ns + "mergeCell").Select(cell => (string?)cell.Attribute("ref")).ToArray();
        // 上边距占第一行、左边距占A列；Matrix标题第二行，明细从第三行/B列开始。
        foreach (string range in new[] { "B3:B4", "C3:C4", "B5:B6", "C5:C6" }) Assert.Contains(range, merges);
        Assert.Equal(8, xml.Descendants(ns + "c").Count(cell => cell.Element(ns + "v") is not null && !((string?)cell.Attribute("r"))!.EndsWith("2", StringComparison.Ordinal)));
    }

    /// <summary>每个横向片都保留父级RowSpan，覆盖行的叶/数值不会误落入重复行头区或重复输出。</summary>
    [Fact]
    public async Task HorizontalPanelsKeepRowSpanAndValueCoordinates()
    {
        var (report, matrix, options) = Source(); matrix.MergeRowHeaders = true; matrix.HorizontalPagination = true;
        report.Pages[0].Settings.Width = 65;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(2, layout.Pages.Count);
        var panels = layout.Pages.Select(Table).ToArray();
        Assert.All(panels, panel => { Assert.Equal(4, panel.ResolveColumnWidths(45).Count); Assert.Equal(4, panel.Rows.SelectMany(row => row.Cells).Count(cell => cell.RowSpan == 2)); Assert.Equal("leaf2", panel.Rows[2].Cells[0].Text); });
        Assert.Equal(Enumerable.Range(1, 8).Select(value => (double)value), panels.SelectMany(panel => panel.Rows).SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    /// <summary>小计与总计行不被并入明细，保持原先标题和聚合；三个层级的同名子路径按父级隔离。</summary>
    [Fact]
    public async Task SubtotalsInterruptDetailHeaderMerges()
    {
        var (report, matrix, options) = Source(); matrix.MergeRowHeaders = true; matrix.ShowSubtotals = true; matrix.ShowColumnTotals = true;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var table = Table(layout.Pages[0]);
        Assert.All(table.Rows.Where(row => row.Cells.Any(cell => cell.Text.Contains(matrix.SubtotalText, StringComparison.Ordinal) || cell.Text == matrix.TotalText)), row => Assert.All(row.Cells, cell => Assert.Equal(1, cell.RowSpan)));
        Assert.Contains(table.Rows.SelectMany(row => row.Cells), cell => cell.NumericValue == 16); // 第一列1/3/5/7的总和。
    }

    /// <summary>短纸分页不能在父级RowSpan内部切断，重复列标题后每页保留一个完整行组。</summary>
    [Fact]
    public async Task VerticalPagesKeepMergedGroupsAtomic()
    {
        var (report, matrix, options) = Source(); matrix.MergeRowHeaders = true;
        report.Pages[0].Settings.Height = 38;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(2, layout.Pages.Count);
        foreach (var page in layout.Pages)
        {
            var table = Table(page); Assert.Equal(3, table.Rows.Count);
            Assert.Equal(2, table.Rows.SelectMany(row => row.Cells).Count(cell => cell.RowSpan == 2));
            Assert.Equal(4, table.Rows.SelectMany(row => row.Cells).Count(cell => cell.NumericValue is not null));
        }
    }

    /// <summary>超长父路径跨多页，页内跨度不越界、续页标题恢复，横向组合也不重复聚合。</summary>
    [Theory]
    [InlineData(false, 1, false)] [InlineData(true, 1, false)]
    [InlineData(false, 2, false)] [InlineData(true, 2, false)]
    [InlineData(false, 1, true)] [InlineData(true, 2, true)]
    public async Task LongGroupsContinueInsidePageBounds(bool horizontal, int headerLevels, bool decorated)
    {
        var (report, matrix, options) = Source();
        matrix.MergeRowHeaders = true; matrix.HorizontalPagination = horizontal;
        report.Pages[0].Settings.Height = 38 + headerLevels * 6; // 每页完整表头+三行明细。
        if (headerLevels == 2) matrix.ColumnDimensions = [new() { Expression = "[Fields.C]" }, new() { Expression = "[Fields.S]" }];
        matrix.Appearance!.Headers = Enumerable.Range(0, headerLevels).Select(_ => new MatrixRowAppearance { Height = 6 }).ToList();
        matrix.Appearance.Detail.RowHeaders = [new() { FontFamily = "Arial", Foreground = "#123456", Bold = true }, new() { Background = "#eeddcc" }, new()];
        if (horizontal) report.Pages[0].Settings.Width = 65;
        if (decorated)
        {
            report.Pages[0].Settings.Height += 12;
            report.Pages[0].Bands.Insert(0, new() { Kind = ReportBandKind.ReportTitle, Height = 6 });
            report.Pages[0].Bands.Insert(0, new() { Kind = ReportBandKind.PageHeader, Height = 6 });
            report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageFooter, Height = 6 });
        }
        List<ReportDataRow> rows = [];
        for (int leaf = 1; leaf <= 8; leaf++) foreach (int column in new[] { 1, 2 })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = "parent", ["Q"] = "child", ["L"] = $"leaf{leaf}", ["C"] = $"col{column}", ["S"] = "fixed", ["V"] = (leaf - 1) * 2 + column }));
        options.ExecutionContext.SetTable(new("Rows", rows));
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(horizontal ? 6 : 3, layout.Pages.Count);
        var tables = layout.Pages.Select(Table).ToArray();
        foreach (var page in layout.Pages)
        {
            var component = Assert.Single(page.Bands.SelectMany(band => band.Components).Where(component => component.SourceName == "M"));
            Assert.True(component.Bounds.Bottom <= report.Pages[0].Settings.Height - 10 - (decorated ? 6 : 0) + .000001);
            var table = Table(page);
            Assert.Equal(headerLevels, table.HeaderRowCount);
            var first = table.Rows[headerLevels];
            Assert.Equal("parent", first.Cells[0].Text);
            Assert.Equal("child", first.Cells[1].Text);
            Assert.Equal(table.Rows.Count - headerLevels, first.Cells[0].RowSpan);
            Assert.Equal(table.Rows.Count - headerLevels, first.Cells[1].RowSpan);
            Assert.Equal("Arial", first.Cells[0].FontFamily); Assert.Equal("#123456", first.Cells[0].Foreground); Assert.True(first.Cells[0].Bold);
            Assert.Equal("#eeddcc", first.Cells[1].Background);
            Assert.All(table.Rows.SelectMany(row => row.Cells), cell => Assert.True(cell.RowSpan <= table.Rows.Count));
        }
        Assert.Equal(Enumerable.Range(1, 16).Select(value => (double)value), tables.SelectMany(table => table.Rows).SelectMany(row => row.Cells)
            .Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(output.Content);
        using ZipArchive zip = new(new MemoryStream(output.Content));
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        int values = 0;
        foreach (var entry in zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var stream = entry.Open(); var xml = XDocument.Load(stream);
            values += xml.Descendants(ns + "c").Count(cell => cell.Element(ns + "v") is not null);
        }
        Assert.Equal(16, values);
        Assert.True(matrix.MergeRowHeaders); Assert.Equal(3, matrix.RowDimensions.Count);
    }

    /// <summary>最小行块也超出正文时明确拒绝，不能在父标题续页后仍遮住页脚或无限换页。</summary>
    [Fact]
    public async Task TooSmallPageFailsClearlyInsteadOfClipping()
    {
        var (report, matrix, options) = Source(); matrix.MergeRowHeaders = true;
        report.Pages[0].Settings.Height = 26;
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, options));
        Assert.Contains("放不下完整表头及至少一行明细", error.Message, StringComparison.Ordinal);
    }

    /// <summary>三层原生标题树包含内层汇总，汇总标题跨剩余行头列；拆分模式仍保留标题列位置与数值。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeThreeLevelHeadersIncludeTheirNestedTotals(bool merge)
    {
        var (report, matrix, options) = Source();
        matrix.UseNativeRowHeaders = true; matrix.MergeRowHeaders = merge; matrix.ShowSubtotals = true; matrix.ShowColumnTotals = true;
        matrix.Appearance!.Subtotals = [new() { RowHeaders = [new(), new() { Text = "Parent total" }, new()] }, new() { RowHeaders = [new(), new(), new() { Text = "Child total" }] }];
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var table = Table(layout.Pages[0]);
        Assert.Equal(10, table.Rows.Count); // 表头+每父级2明细/子汇总/父汇总各4行，再总计。
        var parent = table.Rows[1].Cells[0]; Assert.Equal("A", parent.Text); Assert.Equal(merge ? 4 : 1, parent.RowSpan);
        var child = table.Rows[1].Cells[1]; Assert.Equal("same", child.Text); Assert.Equal(merge ? 3 : 1, child.RowSpan);
        Assert.Equal("Child total", table.Rows[3].Cells[merge ? 0 : 2].Text);
        var parentTotal = table.Rows[4].Cells[merge ? 0 : 1]; Assert.Equal("Parent total", parentTotal.Text); Assert.Equal(2, parentTotal.ColumnSpan);
        Assert.Equal(3, table.Rows[^1].Cells[0].ColumnSpan);
        Assert.Equal(16, table.Rows[^1].Cells[1].NumericValue);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    private static TableLayoutContent Table(ReportLayoutPage page) => Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components).Where(component => component.SourceName == "M")).Content);
    private static (ReportDocument Report, MatrixObject Matrix, ReportLayoutOptions Options) Source()
    {
        MatrixObject matrix = new() { Name = "M", Width = 60, Height = 30, DataSourceName = "Rows", ValueExpression = "[Fields.V]", ExcelNumberFormat = "0", ColumnExpression = "[Fields.C]",
            RowDimensions = [new() { Expression = "[Fields.P]" }, new() { Expression = "[Fields.Q]" }, new() { Expression = "[Fields.L]" }],
            ShowRowTotals = false, ShowColumnTotals = false, ShowSubtotals = false,
            ColumnSizes = new() { RowHeaders = [new() { Width = 10 }, new() { Width = 10 }, new() { Width = 10 }], Detail = new() { Width = 15 } },
            Appearance = new() { Headers = [new() { Height = 6 }], Detail = new() { Height = 6 } } };
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = 100, Height = 150 }, Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 30, Components = [matrix] }] }] };
        ReportExecutionContext context = new(); List<ReportDataRow> rows = [];
        int value = 0;
        foreach (string parent in new[] { "A", "B" }) foreach (string leaf in new[] { "leaf1", "leaf2" }) foreach (int column in new[] { 1, 2 })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = parent, ["Q"] = "same", ["L"] = leaf, ["C"] = column, ["V"] = ++value }));
        context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        return (report, matrix, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
}

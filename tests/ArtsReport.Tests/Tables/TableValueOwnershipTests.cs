using ArtsReport.Tests.Export.Excel;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Export.Excel;
using ArtsReport.Rendering;
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using System.Text;

namespace ArtsReport.Tests.Tables;

/// <summary>同一逻辑格横纵切片可以重复显示，但不能重复持有可累计或重新推断的结构化原值。</summary>
public sealed class TableValueOwnershipTests
{
    /// <summary>两个横向面板各自纵向跨页时，金额仍只能出现一个数值锚点。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task MergedAmountHasOneOwnerAcrossBothAxes(ReportTablePageOrder order)
    {
        var report = Model(order); int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { calls++; return 12.5m; } });
        Assert.Equal(4, layout.Pages.Count); Assert.Equal(1, calls);
        var cells = Cells(layout).Where(cell => cell.Text.Length > 0).ToArray();
        Assert.Equal(4, cells.Length); Assert.All(cells, cell => Assert.Equal("12.5", cell.Text));
        Assert.Single(cells.Where(cell => cell.NumericValue is not null));
        Assert.Equal(3, cells.Count(cell => cell.PreserveText));
    }

    /// <summary>两种页序中数值、日期、累计时长、布尔和可推断文字均只写入一个原生类型格，其余保留显示文字。</summary>
    [Theory]
    [InlineData("number", ReportTablePageOrder.AcrossThenDown)] [InlineData("number", ReportTablePageOrder.DownThenAcross)]
    [InlineData("date", ReportTablePageOrder.AcrossThenDown)] [InlineData("date", ReportTablePageOrder.DownThenAcross)]
    [InlineData("duration", ReportTablePageOrder.AcrossThenDown)] [InlineData("duration", ReportTablePageOrder.DownThenAcross)]
    [InlineData("plain", ReportTablePageOrder.AcrossThenDown)] [InlineData("plain", ReportTablePageOrder.DownThenAcross)]
    [InlineData("boolean", ReportTablePageOrder.AcrossThenDown)] [InlineData("boolean", ReportTablePageOrder.DownThenAcross)]
    public async Task WorkbookKeepsOneTypedValueAndAllDisplayCopies(string kind, ReportTablePageOrder order)
    {
        var report = Model(order); var source = Table(report).Rows[0].Cells[0]; object value = 12.5m;
        string expected = "12.5";
        if (kind != "number") source.NumberFormat = null;
        if (kind == "date") { value = new DateTime(2026, 10, 22); source.ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" }; expected = ((DateTime)value).ToOADate().ToString(CultureInfo.InvariantCulture); }
        if (kind == "duration") { value = TimeSpan.FromDays(2); source.FormatString = "[h]:mm:ss"; expected = "2"; }
        if (kind == "plain") { source.Expression = null; source.Text = "12.5"; }
        if (kind == "boolean") { value = true; expected = "1"; }
        int calls = 0; var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { calls++; return value; } });
        Assert.Equal(kind == "plain" ? 0 : 1, calls);
        var cells = Cells(layout).Where(cell => cell.Text.Length > 0).ToArray(); Assert.Equal(4, cells.Length);
        Assert.Single(cells.Where(cell => !cell.PreserveText)); Assert.All(cells, cell => Assert.Equal(cells[0].Text, cell.Text));
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var native = Values(output.Content); Assert.Single(native); Assert.Equal(expected, native[0]);
        using ZipArchive zip = new(new MemoryStream(output.Content)); XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        int strings = 0;
        foreach (var entry in Sheets(zip)) { using var input = entry.Open(); strings += XDocument.Load(input).Descendants(s + "c").Count(cell => (string?)cell.Attribute("t") == "inlineStr" && cell.Descendants(s + "t").Any(text => text.Value == cells[0].Text)); }
        Assert.Equal(3, strings);
    }

    /// <summary>相同金额的两条业务记录是两个来源，不允许按文字、值或模板名称误去重。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task EqualBusinessRowsRetainSeparateOwners(ReportTablePageOrder order)
    {
        var report = Model(order); report.Pages[0].Bands[0].DataSourceName = "Items";
        ReportExecutionContext context = new(); context.SetTable(new("Items", [new(), new()])); int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (_, _) => { calls++; return 12.5m; } });
        Assert.Equal(2, calls); Assert.Equal(2, Cells(layout).Count(cell => cell.NumericValue == 12.5));
        var values = Values((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Equal(new[] { "12.5", "12.5" }, values);
    }

    /// <summary>多遍总页数布局只在最终结果分配原值，复用同一引擎再次生成也不受上次归属影响。</summary>
    [Fact]
    public async Task FinalPassAndRepeatedCallsDoNotShareOwnershipState()
    {
        var report = Model(ReportTablePageOrder.AcrossThenDown); report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageHeader, Height = 2,
            Components = [new TextObject { Height = 2, Width = 10, Expression = "TotalPages" }] });
        ReportLayoutEngine engine = new(); int amountCalls = 0;
        ReportLayoutOptions options = new() { EvaluateExpression = (text, context) => { if (text == "TotalPages") return context.TotalPages; amountCalls++; return 12.5m; } };
        var first = await engine.LayoutAsync(report, options); Assert.True(amountCalls >= 2); Assert.Single(Cells(first).Where(cell => cell.NumericValue is not null));
        var second = await engine.LayoutAsync(report, options); Assert.Single(Cells(second).Where(cell => cell.NumericValue is not null));
        Assert.Single(Cells(first).Where(cell => cell.NumericValue is not null));
    }

    /// <summary>窄面板只有文字碎片时不抢占原值；后面的宽面板首次完整显示可推断文字才归属。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task PartialTextDoesNotClaimTheOnlyInferableValue(ReportTablePageOrder order)
    {
        var report = Model(order); var table = Table(report); table.Left = 48; table.Width = 52; table.Columns = [new() { Width = 2 }, new() { Width = 50 }];
        var cell = table.Rows[0].Cells[0]; cell.CanBreak = true; cell.Expression = null; cell.NumberFormat = null; cell.Text = "123456789";
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new FixedMetrics() });
        var owner = Assert.Single(Cells(layout).Where(cell => !cell.PreserveText && cell.Text.Length > 0)); Assert.Equal("123456789", owner.Text);
        Assert.Equal(new[] { "123456789" }, Values((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content));
    }

    /// <summary>重复的固定行/列标题各片保留文字，源值归属不能因重复区再次输出而增加。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task RepeatedHeadersAndColumnsCannotCreateMoreOwners(ReportTablePageOrder order)
    {
        var report = Model(order); var table = Table(report); table.Width = 150; table.Columns.Add(new() { Width = 50 });
        table.HeaderRowCount = 1; table.HeaderColumnCount = 1; table.RepeatHeader = true;
        // 明细合并格从第二行起，不能跨重复表头边界；数值标题和正文均为独立来源。
        table.Rows.Insert(0, new() { Height = 5, Cells = [new() { Text = "99", ColumnSpan = 3 }] });
        for (int row = 1; row < table.Rows.Count; row++) table.Rows[row].Cells.Insert(0, new() { Text = $"ID{row}" });
        report.Pages[0].Settings.Width = 100;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => 12.5m });
        Assert.Equal(4, layout.Pages.Count); Assert.Single(Cells(layout).Where(cell => cell.NumericValue is not null));
        var values = Values((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Equal(new[] { "99", "12.5" }, values);
    }

    /// <summary>连续两次导出同一准备结果应完全一致，导出器不能消耗归属状态。</summary>
    [Fact]
    public async Task ExportIsRepeatableAndDoesNotMutatePreparedCells()
    {
        var layout = await new ReportLayoutEngine().LayoutAsync(Model(ReportTablePageOrder.DownThenAcross), new() { EvaluateExpression = (_, _) => 12.5m });
        var exporter = new XlsxReportExporter(); var first = await exporter.RenderAsync(new() { LayoutDocument = layout }); var second = await exporter.RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(Values(first.Content), Values(second.Content)); Assert.Single(Cells(layout).Where(cell => cell.NumericValue is not null));
    }

    /// <summary>内部来源身份不进入模板；三格式重建源后仍由统一布局赋予唯一归属。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task TemplatesDoNotPersistRuntimeOwnership(int kind)
    {
        var report = Model(ReportTablePageOrder.AcrossThenDown);
        IReportTemplateSerializer serializer = kind switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream output = new(); await serializer.WriteAsync(report, output, new());
        Assert.DoesNotContain("PaginationValueOrigin", Encoding.UTF8.GetString(output.ToArray())); output.Position = 0;
        var reopened = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new() { EvaluateExpression = (_, _) => 12.5m });
        Assert.Single(Cells(layout).Where(cell => cell.NumericValue is not null));
        Assert.Equal(new[] { "12.5" }, Values((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content));
    }

    /// <summary>人工原生FRX保存跨两轴同一金额，六格式保留四份显示，XLSX仅一个数值。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task FixtureKeepsDisplayCopiesAndOneWorkbookValue(ReportTablePageOrder order)
    {
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-value-owner.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }); Table(report).PageOrder = order;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => 12.5m });
        Assert.Equal(4, Cells(layout).Count(cell => cell.Text == "12.5")); Assert.Single(Cells(layout).Where(cell => cell.NumericValue is not null));
        Assert.Equal(new[] { "12.5" }, Values((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content));
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout, "12.5");
    }

    private sealed class FixedMetrics : IReportTextFontMetricsProvider
    {
        /// <summary>固定ASCII字宽供窄面板碎片验证。</summary>
        public double MeasureWidth(string text, LayoutComponent style) => text.Length;
        /// <summary>固定每行5mm高，不依赖本机字体。</summary>
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => new() { Ascent = 5 };
        /// <summary>本行指标与固定字体指标一致。</summary>
        public ReportFontMetrics MeasureFontMetrics(string text, LayoutComponent style) => MeasureFontMetrics(style);
    }

    private static IEnumerable<ZipArchiveEntry> Sheets(ZipArchive zip) => zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
    private static string[] Values(byte[] content)
    {
        XlsxSchemaValidationTests.AssertValid(content); using ZipArchive zip = new(new MemoryStream(content)); XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        List<string> values = [];
        foreach (var entry in Sheets(zip)) { using var input = entry.Open(); values.AddRange(XDocument.Load(input).Descendants(s + "v").Select(value => value.Value)); }
        return values.ToArray();
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static IEnumerable<TableLayoutCell> Cells(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(component => component.Content).OfType<TableLayoutContent>().SelectMany(table => table.Rows).SelectMany(row => row.Cells);

    private static ReportDocument Model(ReportTablePageOrder order)
    {
        var cell = new TableCell { Expression = "Amount", ColumnSpan = 2, RowSpan = 4, CanBreak = false,
            NumberFormat = new() { DecimalDigits = 1, UseLocale = false, GroupSeparator = "" } };
        var table = new TableObject { Name = "Values", Width = 100, Height = 40, CanBreak = true, HorizontalPagination = true,
            HeaderRowCount = 0, PageOrder = order, Columns = [new() { Width = 50 }, new() { Width = 50 }],
            Rows = [new() { Height = 10, Cells = [cell] }, new() { Height = 10 }, new() { Height = 10, PageBreak = true }, new() { Height = 10 }] };
        return new() { Pages = [new() { Settings = new() { Width = 50, Height = 100, LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0 },
            Bands = [new() { Kind = ReportBandKind.Data, Height = 40, Components = [table] }] }] };
    }
}

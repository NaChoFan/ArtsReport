using ArtsReport.Tests.Export.Excel;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;
using System.IO.Compression;
using System.Xml.Linq;
using System.Globalization;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Tables;

/// <summary>跨页纵向合并格必须按文本剩余量生成续页锚点，不能丢失正文或整段重复。</summary>
public sealed class TableRowSpanPaginationTests
{
    /// <summary>CanBreak表中的合并格允许在行边界分页，短正文只保留一次，续页补齐空锚点。</summary>
    [Fact]
    public async Task BreakableRowSpanIsClippedToBothPages()
    {
        var report = await Read(false); var layout = await Layout(report);
        var tables = Tables(layout).ToArray(); Assert.Equal(2, tables.Length);
        Assert.Equal(new[] { 2, 2 }, tables.Select(table => table.Rows[0].Cells[0].RowSpan));
        Assert.Equal(new[] { "合并正文", "" }, tables.Select(table => table.Rows[0].Cells[0].Text));
        Assert.Equal(new[] { "R2", "R3" }, tables[1].Rows.Select(row => row.Cells.Last().Text));
    }

    /// <summary>显式行前换页可以落在允许拆分的RowSpan中间，不再被当作非法原子块。</summary>
    [Fact]
    public async Task ExplicitBreakInsideBreakableSpanIsRespected()
    {
        var report = await Read(true); var tables = Tables(await Layout(report)).ToArray();
        Assert.Equal(2, tables.Length); Assert.Equal(new[] { 2, 2 }, tables.Select(table => table.Rows[0].Cells[0].RowSpan));
    }

    /// <summary>跨页正文接续未显示的行，而不是在续页重放完整段落；不修改源模板。</summary>
    [Fact]
    public async Task MultiLineTextIsContinuedWithoutDuplication()
    {
        var report = await Read(false); var cell = Table(report).Rows[0].Cells[0];
        cell.Text = string.Join("\n", Enumerable.Range(0, 6).Select(index => $"L{index}")); cell.WordWrap = false; cell.Padding = new();
        var tables = Tables(await Layout(report, new FixedMetrics(5))).ToArray();
        Assert.Equal(new[] { "L0\nL1\nL2\nL3", "L4\nL5" }, tables.Select(table => table.Rows[0].Cells[0].Text));
        Assert.Equal(4, cell.RowSpan); Assert.Contains("L5", cell.Text);
    }

    /// <summary>CanBreak=false的单格保留原生续页重复全文规则，不误用正文剩余量。</summary>
    [Fact]
    public async Task NonContinuingCellRepeatsCompleteText()
    {
        var report = await Read(false); var cell = Table(report).Rows[0].Cells[0];
        cell.Text = "第一行\n第二行"; cell.CanBreak = false; cell.Padding = new();
        Assert.Equal(new[] { cell.Text, cell.Text }, Tables(await Layout(report, new FixedMetrics(5))).Select(table => table.Rows[0].Cells[0].Text));
    }

    /// <summary>当前片段连一行也放不下时正文转移到后续片段，不能丢掉首行。</summary>
    [Fact]
    public async Task NoCompleteLineMovesTextToContinuation()
    {
        var report = await Read(true); var table = Table(report); foreach (var row in table.Rows) row.PageBreak = false;
        table.Rows[1].PageBreak = true; table.Rows[0].Cells[0].Text = "A\nB"; table.Rows[0].Cells[0].Padding = new();
        var tables = Tables(await Layout(report, new FixedMetrics(15))).ToArray();
        Assert.Equal(new[] { "", "A\nB" }, tables.Select(table => table.Rows[0].Cells[0].Text));
        Assert.Equal(new[] { 1, 3 }, tables.Select(table => table.Rows[0].Cells[0].RowSpan));
    }

    /// <summary>续页剩余文字需要更多高度时，只增长未来最后一行，不回写模板或已输出片段。</summary>
    [Fact]
    public async Task RemainingTextGrowsOnlyFutureLayoutRow()
    {
        var report = await Read(true); var table = Table(report); var cell = table.Rows[0].Cells[0];
        cell.Text = string.Join("\n", Enumerable.Range(0, 10).Select(index => $"L{index}")); cell.Padding = new();
        var tables = Tables(await Layout(report, new FixedMetrics(5))).ToArray();
        Assert.Equal(20, tables[0].Rows.Sum(row => row.Height), 6); Assert.Equal(30, tables[1].Rows.Sum(row => row.Height), 6);
        Assert.Equal(20, tables[1].Rows[1].Height, 6); Assert.All(table.Rows, row => Assert.Equal(10, row.Height, 6));
        Assert.Equal("L4\nL5\nL6\nL7\nL8\nL9", tables[1].Rows[0].Cells[0].Text);
    }

    /// <summary>软折行以Unicode文本元素为边界，Emoji代理对与组合音标不会被切开。</summary>
    [Fact]
    public async Task WrappedUnicodeTextKeepsWholeTextElements()
    {
        var report = await Read(false); var table = Table(report); table.Width = 4; table.Columns = [new() { Width = 2 }, new() { Width = 2 }];
        foreach (var row in table.Rows) row.Height = 5; report.Pages[0].Settings.Height = 10;
        var cell = table.Rows[0].Cells[0]; cell.Text = string.Concat(Enumerable.Repeat("😀a\u0301", 4)); cell.Padding = new();
        var values = Tables(await Layout(report, new FixedMetrics(5))).Select(table => table.Rows[0].Cells[0].Text).ToArray();
        Assert.Equal(2, values.Length); Assert.All(values, text => Assert.Equal("😀a\u0301\n😀a\u0301", text));
        Assert.Equal(cell.Text, string.Concat(values).Replace("\n", "", StringComparison.Ordinal));
    }

    /// <summary>合并金额只保留一个数值锚点，续页空格不可被Excel重新推断成同一笔金额。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NumericValueIsExportedExactlyOnce(bool plainRepeatedText)
    {
        var report = await Read(false); var cell = Table(report).Rows[0].Cells[0]; int calls = 0;
        if (plainRepeatedText) { cell.Text = "12.5"; cell.CanBreak = false; }
        else { cell.Expression = "Amount"; cell.NumberFormat = new() { DecimalDigits = 1, UseLocale = false, GroupSeparator = "" }; }
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { calls++; return 12.5m; } });
        var tables = Tables(layout).ToArray(); Assert.Equal(plainRepeatedText ? 0 : 1, calls);
        if (!plainRepeatedText) Assert.Equal(12.5, tables[0].Rows[0].Cells[0].NumericValue);
        Assert.Null(tables[1].Rows[0].Cells[0].NumericValue);
        Assert.Equal(plainRepeatedText ? "12.5" : "", tables[1].Rows[0].Cells[0].Text); Assert.True(tables[1].Rows[0].Cells[0].PreserveText);
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using ZipArchive zip = new(new MemoryStream(xlsx.Content)); XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        int count = 0;
        foreach (var part in zip.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        { using var input = part.Open(); count += XDocument.Load(input).Descendants(s + "v").Count(value => value.Value == "12.5"); }
        Assert.Equal(1, count);
    }

    /// <summary>分页副本的行高、边框和留白均独立，不允许改变一个片段影响其他片段或模板。</summary>
    [Fact]
    public async Task FragmentsOwnTheirMutableGeometryAndStyles()
    {
        var report = await Read(false); var source = Table(report).Rows[0].Cells[0]; source.Padding = new(); source.BorderSides = new() { Left = new() { Width = 2 } };
        var tables = Tables(await Layout(report)).ToArray();
        tables[0].Rows[0].Height = 99; tables[0].Rows[0].Cells[0].Padding!.Left = 9; tables[0].Rows[0].Cells[0].BorderSides!.Left!.Width = 9;
        Assert.Equal(10, tables[1].Rows[0].Height, 6); Assert.Equal(0, tables[1].Rows[0].Cells[0].Padding!.Left); Assert.Equal(2, tables[1].Rows[0].Cells[0].BorderSides!.Left!.Width);
        Assert.Equal(0, source.Padding.Left); Assert.Equal(2, source.BorderSides.Left.Width); Assert.Equal(4, source.RowSpan);
    }

    /// <summary>宽表两种页序均恢复跨页锚点，六种导出保留四个表片段。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task WideSpansKeepBothPageOrdersAndExports(ReportTablePageOrder order)
    {
        var report = await Read(true); report.Pages[0].Settings.Width = 30; Table(report).PageOrder = order;
        var layout = await Layout(report); var tables = Tables(layout).ToArray();
        Assert.Equal(order == ReportTablePageOrder.AcrossThenDown ? new[] { "合并正文", "R0", "", "R2" } : new[] { "合并正文", "", "R0", "R2" }, tables.Select(table => table.Rows[0].Cells[0].Text));
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout);
    }

    /// <summary>宽表未来行高补差在所有面板可见，而输出后的行高快照相互独立。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task WidePanelsShareOnlyPlanningHeightGrowth(ReportTablePageOrder order)
    {
        var report = await Read(true); report.Pages[0].Settings.Width = 30; var table = Table(report); table.PageOrder = order;
        var cell = table.Rows[0].Cells[0]; cell.Text = string.Join("\n", Enumerable.Range(0, 10).Select(index => $"L{index}")); cell.Padding = new();
        var tables = Tables(await Layout(report, new FixedMetrics(5))).ToArray(); Assert.Equal(4, tables.Length);
        int[] continuations = order == ReportTablePageOrder.AcrossThenDown ? [2, 3] : [1, 3];
        foreach (int index in continuations) Assert.Equal(30, tables[index].Rows.Sum(row => row.Height), 6);
        tables[continuations[0]].Rows[1].Height = 99; Assert.Equal(20, tables[continuations[1]].Rows[1].Height, 6);
        Assert.All(table.Rows, row => Assert.Equal(10, row.Height, 6));
    }

    /// <summary>表格与单格拆分开关在三格式中保留，关闭单格文字接续后续页重复原文。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ThreeFormatsPreserveBreakPolicies(int kind)
    {
        var report = await Read(false); Table(report).Rows[0].Cells[0].CanBreak = false;
        IReportTemplateSerializer serializer = kind switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream output = new(); await serializer.WriteAsync(report, output, new()); output.Position = 0;
        var reopened = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        Assert.True(Table(reopened).CanBreak); Assert.False(Table(reopened).Rows[0].Cells[0].CanBreak);
        Assert.Equal(new[] { "合并正文", "合并正文" }, Tables(await Layout(reopened)).Select(table => table.Rows[0].Cells[0].Text));
    }

    /// <summary>显式禁止拆分的旧产品表仍保持原子合并格；原生缺省true与产品缺省false明确区分。</summary>
    [Fact]
    public async Task LegacyAtomicPolicyAndNativeDefaultRemainExplicit()
    {
        Assert.False(new TableObject().CanBreak); Assert.True(new TableCell().CanBreak);
        Assert.True(Table(await Read(false, true)).CanBreak);
        var report = await Read(false); Table(report).CanBreak = false;
        var tables = Tables(await Layout(report)).ToArray(); Assert.Single(tables); Assert.Equal(4, tables[0].Rows[0].Cells[0].RowSpan);
        using MemoryStream output = new(); var serializer = new FrxReportTemplateSerializer(); await serializer.WriteAsync(report, output, new()); output.Position = 0;
        Assert.False(Table(await serializer.ReadAsync(output, new())).CanBreak);
    }

    /// <summary>KeepRows仍是原子组，放开RowSpan不允许静默拆开保留组。</summary>
    [Fact]
    public async Task KeepRowsRemainsAtomicWhenSpansCanSplit()
    {
        var report = await Read(false); report.Pages[0].Settings.Height = 25; Table(report).Rows[1].KeepRows = 2;
        Assert.Equal(new[] { 1, 2, 1 }, Tables(await Layout(report)).Select(table => table.Rows.Count));
    }

    /// <summary>类型值的显示文字确实需要分段时明确拒绝，不能为了视觉把同一数值写进多个格。</summary>
    [Fact]
    public async Task PartialTypedValueCannotSilentlyDuplicateRawValue()
    {
        var report = await Read(false); var table = Table(report); table.Width = 2; table.Columns = [new() { Width = 1 }, new() { Width = 1 }];
        table.Rows[0].Cells[0].Expression = "Amount"; table.Rows[0].Cells[0].Padding = new();
        table.Rows[0].Cells[0].NumberFormat = new() { DecimalDigits = 0, UseLocale = false, GroupSeparator = "" };
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        { TextMeasurer = new FixedMetrics(5), EvaluateExpression = (_, _) => 123456789m }));
        Assert.Contains("类型值", error.Message);
    }

    /// <summary>补差不能越过用户明确的最大行高，不能为了输出而改写源约束。</summary>
    [Fact]
    public async Task RemainingTextCannotBypassMaximumRowHeight()
    {
        var report = await Read(true); var table = Table(report); table.Rows[3].MaxHeight = 10;
        table.Rows[0].Cells[0].Text = string.Join("\n", Enumerable.Range(0, 10).Select(index => $"L{index}")); table.Rows[0].Cells[0].Padding = new();
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report, new FixedMetrics(5))); Assert.Contains("MaxHeight", error.Message);
        Assert.Equal(10, table.Rows[3].Height, 6);
    }

    /// <summary>测量过程中取消须立即中止切片，不回写原始行高和合并范围。</summary>
    [Fact]
    public async Task CancellationInsideSpanMeasurementIsObserved()
    {
        var report = await Read(false); using CancellationTokenSource cancellation = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report,
            new() { TextMeasurer = new FixedMetrics(5, () => cancellation.Cancel()) }, cancellation.Token));
        Assert.Equal(4, Table(report).Rows[0].Cells[0].RowSpan); Assert.All(Table(report).Rows, row => Assert.Equal(10, row.Height, 6));
    }

    /// <summary>单格接续开关使用现有编辑事务，撤销重做与复制格式链路均保留布尔语义。</summary>
    [Fact]
    public async Task CellBreakPolicyUsesDesignerUndoTransaction()
    {
        var table = Table(await Read(false)); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableCell(table, table.Rows[0].Cells[0], cell => cell.CanBreak = false);
        Assert.False(table.Rows[0].Cells[0].CanBreak);
        await state.UndoAsync(); Assert.True(((TableObject)state.SelectedComponent!).Rows[0].Cells[0].CanBreak);
        await state.RedoAsync(); Assert.False(((TableObject)state.SelectedComponent!).Rows[0].Cells[0].CanBreak);
    }

    /// <summary>保存的人工原生FRX在两种页序中保留十行正文各一次，且六格式均有四个页面片段。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task FixtureKeepsEachTextLineExactlyOnce(ReportTablePageOrder order)
    {
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-rowspan-pages.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }); Table(report).PageOrder = order;
        var layout = await Layout(report, new FixedMetrics(5)); var tables = Tables(layout).ToArray();
        string[] lines = tables.SelectMany(table => table.Rows).SelectMany(row => row.Cells).SelectMany(cell => cell.Text.Split('\n')).Where(text => text.StartsWith("Span-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(Enumerable.Range(0, 10).Select(index => $"Span-{(char)('A' + index)}"), lines);
        Assert.Contains("Span-A", tables[0].Rows[0].Cells[0].Text);
        Assert.Contains("Span-J", tables[order == ReportTablePageOrder.AcrossThenDown ? 2 : 1].Rows[0].Cells[0].Text);
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout);
    }

    /// <summary>即使某个横向面板自身没有跨行格，已物化的重复表头也不再共享规划期高度。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task EveryMaterializedHeaderOwnsItsHeight(ReportTablePageOrder order)
    {
        var report = await Read(true); var table = Table(report); table.PageOrder = order; report.Pages[0].Settings.Width = 30;
        table.Rows.Insert(0, new() { Height = 5, Cells = [new() { Text = "左标题" }, new() { Text = "右标题" }] });
        table.RepeatHeader = true; table.HeaderRowCount = 1;
        var tables = Tables(await Layout(report)).ToArray(); Assert.Equal(4, tables.Length);
        for (int index = 0; index < tables.Length; index++)
        {
            tables[index].Rows[0].Height = 99;
            for (int other = 0; other < tables.Length; other++) if (other != index) Assert.Equal(5, tables[other].Rows[0].Height, 6);
            tables[index].Rows[0].Height = 5;
        }
        Assert.Equal(5, table.Rows[0].Height, 6);
    }

    private sealed class FixedMetrics(double height, Action? onMeasure = null) : IReportTextFontMetricsProvider
    {
        /// <summary>使用完整文本元素计数，为Unicode分段断言提供确定性宽度。</summary>
        public double MeasureWidth(string text, LayoutComponent style) { onMeasure?.Invoke(); return new StringInfo(text).LengthInTextElements; }
        /// <summary>每行使用固定毫米行高，不依赖测试机器字体。</summary>
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => new() { Ascent = height };
        /// <summary>实际文字包络与固定字体包络一致。</summary>
        public ReportFontMetrics MeasureFontMetrics(string text, LayoutComponent style) => MeasureFontMetrics(style);
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static Task<ReportLayoutDocument> Layout(ReportDocument report, IReportTextMeasurer? measurer = null) => new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = measurer, EvaluateExpression = (text, _) => text.Trim('[', ']') });
    private static IEnumerable<TableLayoutContent> Tables(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => component.Content).OfType<TableLayoutContent>();
    private static async Task<ReportDocument> Read(bool forceBreak, bool nativeDefault = false)
    {
        string source = $"<Report><ReportPage PaperWidth=\"60\" PaperHeight=\"{(forceBreak ? 100 : 20)}\" LeftMargin=\"0\" RightMargin=\"0\" TopMargin=\"0\" BottomMargin=\"0\"><DataBand Height=\"151.2\"><TableObject Name=\"Merged\" Width=\"226.8\" Height=\"151.2\" CanBreak=\"true\" FixedRows=\"0\" RepeatHeaders=\"false\"><TableColumn Width=\"113.4\"/><TableColumn Width=\"113.4\"/><TableRow Height=\"37.8\"><TableCell Text=\"合并正文\" RowSpan=\"4\"/><TableCell Text=\"R0\"/></TableRow>";
        for (int row = 1; row < 4; row++) source += $"<TableRow Height=\"37.8\" {(row == 2 && forceBreak ? "PageBreak=\"true\"" : "")}><TableCell Text=\"覆盖格\"/><TableCell Text=\"R{row}\"/></TableRow>";
        source += "</TableObject></DataBand></ReportPage></Report>";
        if (nativeDefault) source = source.Replace(" CanBreak=\"true\"", "", StringComparison.Ordinal);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
}

using ArtsReport.Tests.Export.Excel;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Common;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.Abstractions;
using Microsoft.AspNetCore.Components;
using System.Reflection;

namespace ArtsReport.Tests.Tables;

/// <summary>列AutoSize必须在行高测量前解析，不能把原生策略只当作一个未使用属性。</summary>
public sealed class TableAutoColumnWidthTests
{
    /// <summary>确定性整串测量为14mm，自动列从10mm增长；随后同一文字一行4mm，不再按旧宽折两行。</summary>
    [Fact]
    public async Task NativeColumnWidthResolvesBeforeAutomaticRowHeight()
    {
        string xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-autowidth.frx"));
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var source = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics() });
        var component = Assert.Single(layout.Pages[0].Bands[0].Components); var table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(14, component.Bounds.Width, 6); Assert.Equal(14, Assert.Single(table.ResolveColumnWidths(component.Bounds.Width)), 6);
        Assert.Equal(4, table.Rows[0].Height); Assert.Equal(10, source.Columns[0].Width, 6); Assert.Equal(2, source.Rows[0].Height, 6);
        Assert.Equal(5000 / 3.78, source.Columns[0].MaxWidth!.Value, 6);
    }

    /// <summary>自动列可增长收缩，固定列保留原有物理范围，源设计宽不变。</summary>
    [Theory]
    [InlineData(5, true, 14)] [InlineData(30, true, 14)] [InlineData(5, false, 5)]
    public async Task AutomaticWidthsCanGrowAndShrink(double design, bool automatic, double expected)
    {
        var (report, table) = Create(); table.Width = design; table.Columns[0].Width = design; table.Columns[0].AutoSize = automatic;
        Assert.Equal(expected, (await Layout(report)).Bounds.Width); Assert.Equal(design, table.Columns[0].Width);
    }

    /// <summary>上下限用于运行尺寸，明确零不被解析成缺省均分。</summary>
    [Theory]
    [InlineData(true, 20, null, 20)] [InlineData(true, 0, 5d, 5)] [InlineData(true, 0, 0d, 0)]
    [InlineData(false, 12, null, 12)] [InlineData(false, 0, 5d, 5)]
    public async Task WidthConstraintsKeepTheirMeaning(bool automatic, double minimum, double? maximum, double expected)
    {
        var (report, table) = Create(); var definition = table.Columns[0]; definition.AutoSize = automatic; definition.MinWidth = minimum; definition.MaxWidth = maximum;
        var component = await Layout(report); var content = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(expected, component.Bounds.Width); Assert.Equal(expected, Assert.Single(content.ResolveColumnWidths(component.Bounds.Width)));
        if (expected == 0) Assert.Equal(0, Assert.Single(content.ResolveColumnWidths(100)));
    }

    /// <summary>跨列格只向末尾自动列补差，不能扩大固定列或突破最后一列上限。</summary>
    [Theory]
    [InlineData(false, true, null, 5, 15)] [InlineData(false, true, 8d, 5, 8)] [InlineData(true, false, null, 1, 5)]
    public async Task SpannedWidthDeficitTargetsLastAutomaticColumn(bool firstAuto, bool lastAuto, double? maximum, double first, double last)
    {
        var (report, table) = Create(); table.Columns = [new() { Width = 5, AutoSize = firstAuto }, new() { Width = 5, AutoSize = lastAuto, MaxWidth = maximum }];
        table.Rows[0].Cells[0].Text = "ABCDEFGHIJKLMNOPQRST"; table.Rows[0].Cells[0].ColumnSpan = 2;
        table.Rows.Add(new() { Height = 2, Cells = [Cell("x"), Cell("x")] });
        var component = await Layout(report); var widths = Assert.IsType<TableLayoutContent>(component.Content).ResolveColumnWidths(component.Bounds.Width);
        Assert.Equal(new[] { first, last }, widths); Assert.Equal(5, table.Columns[1].Width);
    }

    /// <summary>当自动列参与时，其他显式列是物理宽度，不按过期的占位外框二次同比拉伸。</summary>
    [Fact]
    public async Task ExplicitFixedColumnIsNotStretchedToOldFrame()
    {
        var (report, table) = Create(); table.Width = 200; table.Columns.Add(new() { Width = 5 }); table.Rows[0].Cells.Add(Cell("x"));
        var component = await Layout(report); Assert.Equal(19, component.Bounds.Width);
        Assert.Equal(new[] { 14d, 5d }, Assert.IsType<TableLayoutContent>(component.Content).ResolveColumnWidths(component.Bounds.Width)); Assert.Equal(200, table.Width);
    }

    /// <summary>宽度以最长显式行、实际字号覆盖及左右留白计算，垂直留白不扩大列宽。</summary>
    [Fact]
    public async Task ExplicitLinesFontAndPaddingUseSharedWidthMeasurement()
    {
        var (report, table) = Create(); var cell = table.Rows[0].Cells[0]; cell.Text = "A\nBB"; cell.FontSize = 20;
        cell.Padding = new() { Left = 1, Right = 2, Top = 9, Bottom = 9 };
        Assert.Equal(7, (await Layout(report)).Bounds.Width);
    }

    /// <summary>三格式保留自动列、null无限与明确零上限，重开后仍按定义测量。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ColumnPolicyRoundTripsAllFormats(int format)
    {
        foreach (double? maximum in new double?[] { null, 0, 7 })
        {
            var (report, table) = Create(); table.Columns[0].MaxWidth = maximum;
            IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
            using MemoryStream buffer = new(); await serializer.WriteAsync(report, buffer, new()); buffer.Position = 0;
            report = await serializer.ReadAsync(buffer, new()); var definition = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]).Columns[0];
            Assert.True(definition.AutoSize);
            if (maximum is null) Assert.Null(definition.MaxWidth); else Assert.Equal(maximum.Value, definition.MaxWidth!.Value, 6);
            Assert.Equal(maximum is null ? 14 : Math.Min(14, maximum.Value), (await Layout(report)).Bounds.Width, 6);
        }
    }

    /// <summary>续页复制保持零宽列，不能在分页后的解析中把它变成正权重。</summary>
    [Fact]
    public async Task PaginationPreservesResolvedZeroColumn()
    {
        var (report, table) = Create(); table.Columns = [new() { Width = 10, AutoSize = true, MaxWidth = 0 }, new() { Width = 10 }];
        table.Width = 20; table.Height = 32; table.Rows = Enumerable.Range(0, 4).Select(_ => new TableRow { Height = 8, Cells = [Cell("a"), Cell("b")] }).ToList();
        var page = report.Pages[0]; page.Settings.Height = 25; page.Settings.TopMargin = 0; page.Settings.BottomMargin = 0;
        page.Bands[0].Height = 32; page.Bands.Add(new() { Kind = ReportBandKind.PageFooter, Height = 5 });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics() }); Assert.Equal(2, layout.Pages.Count);
        var parts = layout.Pages.SelectMany(item => item.Bands).SelectMany(band => band.Components).Where(component => component.Content is TableLayoutContent).ToArray();
        Assert.Equal(2, parts.Length); Assert.All(parts, part => Assert.Equal(new[] { 0d, 10d }, Assert.IsType<TableLayoutContent>(part.Content).ResolveColumnWidths(part.Bounds.Width)));
    }

    /// <summary>宽高测量与XLSX只消费一次表达式结果，导出继续遵循显式留白策略。</summary>
    [Fact]
    public async Task WidthHeightAndExportDoNotRepeatExpression()
    {
        var (report, table) = Create(); table.Rows[0].AutoSize = true; table.Rows[0].Cells[0].Expression = "[Fields.Value]"; int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics(), EvaluateExpression = (_, _) => { calls++; return "AAAA BBBB CCCC"; } });
        Assert.Equal(1, calls); Assert.Equal(14, layout.Pages[0].Bands[0].Components[0].Bounds.Width);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay } });
        XlsxSchemaValidationTests.AssertValid(output.Content); Assert.Equal(1, calls);
    }

    /// <summary>范围错误在提交前拒绝，不产生撤销记录，直接布局也必须明确失败。</summary>
    [Theory]
    [InlineData(double.NaN, null)] [InlineData(-1, null)] [InlineData(5, 4d)] [InlineData(0, double.PositiveInfinity)]
    public async Task InvalidWidthRangesAreRejected(double minimum, double? maximum)
    {
        var (report, table) = Create(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableColumnSizing(table, 0, new() { AutoSize = true, MinWidth = minimum, MaxWidth = maximum });
        Assert.NotNull(state.ErrorMessage); Assert.False(state.CanUndo); Assert.Equal(0, table.Columns[0].MinWidth);
        table.Columns[0].MinWidth = minimum; table.Columns[0].MaxWidth = maximum;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>旧模板缺少显式列时，补齐与策略修改属于同一撤销，不能先在撤销之外改变结构。</summary>
    [Fact]
    public async Task MissingColumnDefinitionsAreCreatedInsideUndoTransaction()
    {
        var (_, table) = Create(); table.Columns.Clear(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableColumnSizing(table, 0, new() { AutoSize = true, MinWidth = 2, MaxWidth = 7 }); Assert.True(Assert.Single(table.Columns).AutoSize);
        await state.UndoAsync(); Assert.Empty(Assert.IsType<TableObject>(state.SelectedComponent).Columns);
        await state.RedoAsync(); Assert.Equal(7, Assert.Single(Assert.IsType<TableObject>(state.SelectedComponent).Columns).MaxWidth);
    }

    /// <summary>新插列继承邻列的尺寸策略，而列宽归一化不能清除自动开关。</summary>
    [Fact]
    public void InsertedColumnInheritsSizingPolicy()
    {
        var (_, table) = Create(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        table.Columns[0].MinWidth = 2; table.Columns[0].MaxWidth = 7; state.InsertTableColumn(table, 1);
        Assert.True(table.Columns[1].AutoSize); Assert.Equal(2, table.Columns[1].MinWidth); Assert.Equal(7, table.Columns[1].MaxWidth);
    }

    /// <summary>属性面板的空与零上限事件分别进入统一状态入口。</summary>
    [Fact]
    public void InspectorKeepsNullableColumnLimit()
    {
        var (_, table) = Create(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        PropertyInspector inspector = new(); typeof(PropertyInspector).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(inspector, state);
        var setter = typeof(PropertyInspector).GetMethod("UpdateTableColumnMaximum", BindingFlags.NonPublic | BindingFlags.Instance)!;
        setter.Invoke(inspector, [table, 0, new ChangeEventArgs { Value = "0" }]); Assert.Equal(0, table.Columns[0].MaxWidth);
        setter.Invoke(inspector, [table, 0, new ChangeEventArgs { Value = "" }]); Assert.Null(table.Columns[0].MaxWidth);
    }

    /// <summary>模板校验给出结构化列约束错误，便于预览前定位。</summary>
    [Fact]
    public void TemplateValidationReportsInvalidColumnRange()
    {
        var (report, table) = Create(); table.Columns[0].MinWidth = 3; table.Columns[0].MaxWidth = 2;
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TABLE_COLUMN_SIZE_INVALID");
    }

    /// <summary>真实Skia整形宽度驱动运行列宽，源列不被写回字体测量结果。</summary>
    [Fact]
    public async Task NativeSkiaWidthDrivesAutomaticColumn()
    {
        var (report, table) = Create(); table.Rows[0].Cells[0].Text = "AV fi"; SkiaReportTextMeasurer metrics = new();
        double expected = metrics.MeasureWidth("AV fi", new() { FontFamily = table.FontFamily, FontSize = 10 });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = metrics });
        Assert.Equal(expected, layout.Pages[0].Bands[0].Components[0].Bounds.Width, 6); Assert.Equal(10, table.Columns[0].Width);
    }

    /// <summary>整串宽度测量中取消必须传播，不能发布部分计算后的列宽。</summary>
    [Fact]
    public async Task ColumnMeasurementCancellationPreservesSource()
    {
        var (report, table) = Create(); using CancellationTokenSource cancellation = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report,
            new() { TextMeasurer = new HookMetrics(text => { cancellation.Cancel(); return text.Length; }) }, cancellation.Token));
        Assert.Equal(10, table.Columns[0].Width);
    }

    /// <summary>宽度测量返回NaN时明确拒绝，不回退为按字符数猜测。</summary>
    [Fact]
    public async Task InvalidColumnMeasurementFailsExplicitly()
    {
        var (report, _) = Create();
        await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new HookMetrics(_ => double.NaN) }));
    }

    private sealed class HookMetrics(Func<string, double> measure) : IReportTextMeasurer
    {
        public double MeasureWidth(string text, LayoutComponent style) => measure(text);
    }

    private static TableCell Cell(string text) => new() { Text = text, Padding = new() };
    private static (ReportDocument Report, TableObject Table) Create()
    {
        TableObject table = new() { Name = "AutoColumns", Width = 10, Height = 2, FontSize = 10,
            Columns = [new() { Width = 10, AutoSize = true }], Rows = [new() { Height = 2, Cells = [Cell("AAAA BBBB CCCC")] }] };
        return (new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 40, Components = [table] }] }] }, table);
    }
    private static async Task<LayoutComponent> Layout(ReportDocument report)
        => Assert.Single((await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics() })).Pages[0].Bands[0].Components);

    private sealed class Metrics : IReportFontMetricsProvider
    {
        public double MeasureWidth(string text, LayoutComponent style) => text.Length * (style.FontSize ?? 10) / 10;
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => new() { Ascent = 3, Descent = 1 };
    }
}

using ArtsReport.Tests.Export.Excel;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Common;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.Abstractions;
using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Tables;

/// <summary>原生表格自动行高必须进入测量与分页，而不只是保留FRX属性。</summary>
public sealed class TableAutoRowHeightTests
{
    /// <summary>确定性真实测量策略给出两行各4mm，原来2mm的行应扩张到8mm，源定义保持不变。</summary>
    [Fact]
    public async Task NativeAutoRowUsesMeasuredWrappedHeight()
    {
        string xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-autosize.frx"));
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var source = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics() });
        var component = Assert.Single(layout.Pages[0].Bands[0].Components);
        Assert.Equal(8, Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Height, 6);
        Assert.Equal(8, component.Bounds.Height, 6); Assert.Equal(2, source.Rows[0].Height, 6);
        Assert.Equal(1000 / 3.78, source.Rows[0].MaxHeight!.Value, 6);
    }

    /// <summary>设计行高不是自动行的下限，内容可增长或收缩；关闭自动行则保持固定高度。</summary>
    [Theory]
    [InlineData(2, true, 8)] [InlineData(30, true, 8)] [InlineData(2, false, 2)]
    public async Task AutomaticRowsCanGrowAndShrink(double design, bool auto, double expected)
    {
        var (report, table) = Create(); table.Rows[0].Height = design; table.Height = design; table.Rows[0].AutoSize = auto;
        var component = await Layout(report); Assert.Equal(expected, Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Height);
        Assert.Equal(expected, component.Bounds.Height); Assert.Equal(design, table.Rows[0].Height);
    }

    /// <summary>显式上下限限制测量值，固定行的尺寸约束同样生效。</summary>
    [Theory]
    [InlineData(true, 10, null, 10)] [InlineData(true, 0, 5d, 5)] [InlineData(true, 0, 0d, 0)] [InlineData(false, 5, 6d, 5)]
    public async Task ConstraintsBoundActualHeight(bool auto, double minimum, double? maximum, double expected)
    {
        var (report, table) = Create(); var row = table.Rows[0]; row.AutoSize = auto; row.MinHeight = minimum; row.MaxHeight = maximum;
        var component = await Layout(report); Assert.Equal(expected, Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Height);
        Assert.Equal(expected, component.Bounds.Height);
    }

    /// <summary>跨行补差仅作用于最后一行且受上限限制，不能偷偷增长固定行。</summary>
    [Theory]
    [InlineData(true, null, 2, 6)] [InlineData(true, 5d, 2, 5)] [InlineData(false, null, 4, 2)]
    public async Task RowSpanDeficitTargetsLastAutomaticRow(bool lastAuto, double? maximum, double first, double last)
    {
        var (report, table) = Create(); table.Width = 20; table.Columns = [new() { Width = 10 }, new() { Width = 10 }];
        var span = table.Rows[0].Cells[0]; span.RowSpan = 2;
        table.Rows[0].AutoSize = !lastAuto; table.Rows[0].Cells.Add(Cell("x"));
        table.Rows.Add(new() { Height = 2, AutoSize = lastAuto, MaxHeight = maximum, Cells = [Cell("x")] }); table.Height = 4;
        var rows = Assert.IsType<TableLayoutContent>((await Layout(report)).Content).Rows;
        Assert.Equal(first, rows[0].Height); Assert.Equal(last, rows[1].Height); Assert.Equal(2, table.Rows[1].Height);
    }

    /// <summary>合并列按总宽度测量，关闭折行仍保留显式换行。</summary>
    [Theory]
    [InlineData(true, true, "AAAA BBBB CCCC", 4)]
    [InlineData(false, false, "AAAA BBBB CCCC", 4)]
    [InlineData(false, false, "AAAA\nBBBB", 8)]
    public async Task ColumnSpansAndWrapUseSharedMeasurement(bool span, bool wrap, string text, double expected)
    {
        var (report, table) = Create(); var cell = table.Rows[0].Cells[0]; cell.Text = text; cell.WordWrap = wrap;
        if (span) { table.Width = 20; cell.ColumnSpan = 2; }
        Assert.Equal(expected, Assert.IsType<TableLayoutContent>((await Layout(report)).Content).Rows[0].Height);
    }

    /// <summary>字体覆盖和四边留白参与同一尺寸计算，不能只量默认字体或忘记垂直留白。</summary>
    [Fact]
    public async Task CellFontAndPaddingAffectHeight()
    {
        var (report, table) = Create(); var cell = table.Rows[0].Cells[0]; cell.Text = "AAAA BBBB"; cell.FontSize = 20;
        cell.Padding = new() { Left = 2, Right = 2, Top = 1, Bottom = 3 };
        Assert.Equal(20, Assert.IsType<TableLayoutContent>((await Layout(report)).Content).Rows[0].Height);
    }

    /// <summary>三种模板均保留自动开关及空/零/有限最大值的区别。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task RowSizingRoundTripsAllFormats(int format)
    {
        foreach (double? maximum in new double?[] { null, 6, 0 })
        {
            var (report, table) = Create(); table.Rows[0].MaxHeight = maximum;
            IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
            using MemoryStream buffer = new(); await serializer.WriteAsync(report, buffer, new()); buffer.Position = 0;
            report = await serializer.ReadAsync(buffer, new()); var row = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]).Rows[0];
            Assert.True(row.AutoSize); Assert.Equal(maximum, row.MaxHeight);
            Assert.Equal(maximum is null ? 8 : Math.Min(8, maximum.Value), Assert.IsType<TableLayoutContent>((await Layout(report)).Content).Rows[0].Height, 6);
        }
    }

    /// <summary>尺寸属性编辑与插行继承都使用状态事务，撤销恢复所有定义而不写入运行测量值。</summary>
    [Fact]
    public async Task DesignerSizingUndoAndInsertionInheritance()
    {
        var (_, table) = Create(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableRowSizing(table.Rows[0], true, 3, 9); state.InsertTableRow(table, 1);
        Assert.True(table.Rows[1].AutoSize); Assert.Equal(3, table.Rows[1].MinHeight); Assert.Equal(9, table.Rows[1].MaxHeight);
        await state.UndoAsync(); await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(0, table.Rows[0].MinHeight); Assert.Null(table.Rows[0].MaxHeight); Assert.Equal(2, table.Rows[0].Height);
    }

    /// <summary>非法上下限在布局中明确失败，在编辑器中拒绝并保留模型和撤销栈。</summary>
    [Theory]
    [InlineData(double.NaN, null)] [InlineData(-1, null)] [InlineData(5, 4d)] [InlineData(0, double.PositiveInfinity)]
    public async Task InvalidConstraintsDoNotSilentlyClamp(double minimum, double? maximum)
    {
        var (report, table) = Create(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableRowSizing(table.Rows[0], true, minimum, maximum); Assert.NotNull(state.ErrorMessage); Assert.False(state.CanUndo);
        table.Rows[0].MinHeight = minimum; table.Rows[0].MaxHeight = maximum;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>正文只求值一次，动态尺寸直接传入XLSX包并通过Schema校验。</summary>
    [Fact]
    public async Task EvaluatedTextIsNotExecutedAgainForMeasurementOrExport()
    {
        var (report, table) = Create(); table.Rows[0].Cells[0].Expression = "[Fields.Value]"; int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics(), EvaluateExpression = (_, _) => { calls++; return "AAAA BBBB CCCC"; } });
        Assert.Equal(1, calls); Assert.Equal(8, Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content).Rows[0].Height);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay } });
        XlsxSchemaValidationTests.AssertValid(output.Content); Assert.Equal(1, calls);
    }

    /// <summary>真实Skia宿主的字体包络驱动普通表格尺寸，而不是测试测量器或固定字符高度。</summary>
    [Fact]
    public async Task NativeSkiaMetricsDriveExplicitLines()
    {
        var (report, table) = Create(); table.Rows[0].Cells[0].Text = "A\nA"; table.Rows[0].Cells[0].WordWrap = false;
        SkiaReportTextMeasurer metrics = new(); var style = new LayoutComponent { FontFamily = table.FontFamily, FontSize = 10 };
        var font = metrics.MeasureFontMetrics("A", style); double expected = 2 * (font.Ascent + font.Descent + font.Leading);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = metrics });
        Assert.Equal(expected, Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content).Rows[0].Height, 6);
    }

    /// <summary>测量后的8mm行进入真实分页，不能仍按2mm设计行高把四行塞进一页或在续页重复求值。</summary>
    [Fact]
    public async Task MeasuredRowsDrivePaginationWithoutRepeatingExpressions()
    {
        var (report, table) = Create(); table.Rows = Enumerable.Range(0, 4).Select(_ => new TableRow { Height = 2, AutoSize = true, Cells = [new() { Expression = "[Fields.Value]", Padding = new() }] }).ToList();
        table.Height = 8; var page = report.Pages[0]; page.Settings.Height = 25; page.Settings.TopMargin = 0; page.Settings.BottomMargin = 0;
        page.Bands[0].Height = 8; page.Bands.Add(new() { Kind = ReportBandKind.PageFooter, Height = 5 }); int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics(), EvaluateExpression = (_, _) => { calls++; return "AAAA BBBB CCCC"; } });
        Assert.Equal(2, layout.Pages.Count); Assert.Equal(4, calls);
        var parts = layout.Pages.SelectMany(item => item.Bands).SelectMany(band => band.Components).Where(component => component.Content is TableLayoutContent).ToArray();
        Assert.Equal(2, parts.Length); Assert.All(parts, part =>
        {
            var rows = Assert.IsType<TableLayoutContent>(part.Content).Rows; Assert.Equal(2, rows.Count); Assert.All(rows, row => Assert.Equal(8, row.Height));
            Assert.True(part.Bounds.Bottom <= 20.000001);
        });
        Assert.All(table.Rows, row => Assert.Equal(2, row.Height));
    }

    /// <summary>测量中取消必须传播，不能完成一个只测量了部分行的布局。</summary>
    [Fact]
    public async Task MeasurementCancellationDoesNotPublishPartialGeometry()
    {
        var (report, table) = Create(); using CancellationTokenSource cancellation = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report,
            new() { TextMeasurer = new InterruptingMetrics(cancellation) }, cancellation.Token));
        Assert.Equal(2, table.Rows[0].Height);
    }

    /// <summary>非法测量值必须诊断，不回退为字符估算后宣称完成。</summary>
    [Fact]
    public async Task InvalidMeasuredWidthFailsExplicitly()
    {
        var (report, _) = Create();
        await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new InterruptingMetrics(null) }));
    }

    /// <summary>属性面板数值事件能区分空上限和零上限，状态事务继续负责范围校验。</summary>
    [Fact]
    public void InspectorPreservesNullableMaximumIntent()
    {
        var (_, table) = Create(); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        PropertyInspector inspector = new(); typeof(PropertyInspector).GetProperty("State", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(inspector, state);
        var setter = typeof(PropertyInspector).GetMethod("UpdateTableRowMaximum", BindingFlags.NonPublic | BindingFlags.Instance)!;
        setter.Invoke(inspector, [table.Rows[0], new ChangeEventArgs { Value = "0" }]); Assert.Equal(0, table.Rows[0].MaxHeight);
        setter.Invoke(inspector, [table.Rows[0], new ChangeEventArgs { Value = "" }]); Assert.Null(table.Rows[0].MaxHeight); Assert.True(state.CanUndo);
    }

    /// <summary>模板校验给出结构化行高错误，不必等到预览时才能发现矛盾范围。</summary>
    [Fact]
    public void TemplateValidatorReportsRowLimits()
    {
        var (report, table) = Create(); table.Rows[0].MinHeight = 3; table.Rows[0].MaxHeight = 2;
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TABLE_ROW_SIZE_INVALID");
    }

    private sealed class InterruptingMetrics(CancellationTokenSource? cancellation) : IReportTextMeasurer
    {
        public double MeasureWidth(string text, LayoutComponent style) { cancellation?.Cancel(); return cancellation is null ? double.NaN : text.Length; }
    }

    private static TableCell Cell(string text) => new() { Text = text, Padding = new() };
    private static (ReportDocument Report, TableObject Table) Create()
    {
        TableObject table = new() { Name = "AutoRows", Width = 10, Height = 2, FontSize = 10,
            Rows = [new() { Height = 2, AutoSize = true, Cells = [Cell("AAAA BBBB CCCC")] }] };
        return (new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 40, Components = [table] }] }] }, table);
    }
    private static async Task<LayoutComponent> Layout(ReportDocument report)
        => Assert.Single((await new ReportLayoutEngine().LayoutAsync(report, new() { TextMeasurer = new Metrics() })).Pages[0].Bands[0].Components);

    private sealed class Metrics : IReportTextMeasurer, IReportFontMetricsProvider
    {
        public double MeasureWidth(string text, LayoutComponent style) => text.Length;
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) => new() { Ascent = 3 * (style.FontSize ?? 10) / 10, Descent = (style.FontSize ?? 10) / 10 };
    }
}

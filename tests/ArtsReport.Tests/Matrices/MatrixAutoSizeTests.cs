using ArtsReport.Tests.Export.Excel;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Matrices;

/// <summary>完整Matrix尺寸统一计算、角色限制、合并补差与三格式产品开关回归。</summary>
public sealed class MatrixAutoSizeTests
{
    /// <summary>产品三格式保存自动开关，生成真实宽高，分页不重算指标，XLSX继续保留数值与合并。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task AutoSizeRoundTripsAndShrinksRuntimeBounds(TemplateFormat format)
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true; matrix.Width = 200;
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true }); matrix = Matrix(report); Assert.True(matrix.AutoSize);
        var layout = await Layout(report); var component = Component(layout); var table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(table.ColumnWidths.Sum(), component.Bounds.Width, 6); Assert.True(component.Bounds.Width < 200);
        Assert.Equal(table.Rows.Sum(row => row.Height), component.Bounds.Height, 6);
        Assert.Equal(2, table.Rows[0].Cells[0].ColumnSpan); Assert.Equal(2, table.Rows[0].Cells[0].RowSpan);
        Assert.Equal(new[] { 1d, 2d, 3d, 4d }, table.Rows.SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
        Assert.Equal(200, matrix.Width);
    }

    /// <summary>自动宽度仍受对应角色最大值限制；合并文字补差不会突破最后一列的上限。</summary>
    [Fact]
    public async Task RoleMaximumsLimitSpannedCornerAndWrapHeight()
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true;
        matrix.ColumnSizes!.RowHeaders[0].MaxWidth = 4; matrix.ColumnSizes.RowHeaders[1].MaxWidth = 5;
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report)).Content);
        // 首列按正文p测得3毫米；合并补差只改最后一列，不把首列强行填满最大值。
        Assert.Equal(3, table.ColumnWidths[0]); Assert.Equal(5, table.ColumnWidths[1]);
        Assert.True(table.Rows.Take(2).Sum(row => row.Height) > 2 * (10 * 25.4 / 72 * 1.2 + 1));
    }

    /// <summary>跨行角区需要多行时只向最后一行补差，源角色行高和跨度不改写。</summary>
    [Fact]
    public async Task CornerHeightDeficitGoesToLastSpannedRow()
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true;
        matrix.Appearance!.Headers[0].RowHeaders[0].Text = "a\nb\nc\nd";
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report)).Content);
        Assert.True(table.Rows[1].Height > table.Rows[0].Height);
        Assert.Equal(6, matrix.Appearance.Headers[0].Height, 6);
        Assert.Equal(2, matrix.Appearance.Headers[0].RowHeaders[0].RowSpan);
    }

    /// <summary>关闭自动尺寸不调用字体策略，既有手工行高及原模板占位下限保留。</summary>
    [Fact]
    public async Task DisabledAutoSizeDoesNotMeasure()
    {
        var report = await Load(); Matrix(report).AutoSize = false;
        var layout = await Layout(report, new RejectMeasurement());
        Assert.All(Assert.IsType<TableLayoutContent>(Component(layout).Content).Rows, row => Assert.Equal(6, row.Height, 6));
    }

    /// <summary>先按测量后的真实宽高构造一列一行的分页容量；各片重复完整角区但数值不重复，分页不再次测量。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AutoSizedMatrixUsesMeasuredGeometryOnHorizontalAndVerticalPages(bool verticalMetrics)
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true; matrix.HorizontalPagination = true;
        Probe baselineProbe = verticalMetrics ? new VerticalProbe() : new Probe(); var baseline = await Layout(report, baselineProbe);
        var complete = Assert.IsType<TableLayoutContent>(Component(baseline).Content);
        double headerWidth = complete.ColumnWidths.Take(complete.HeaderColumnCount).Sum();
        double valueWidth = complete.ColumnWidths.Skip(complete.HeaderColumnCount).Max();
        double headerHeight = complete.Rows.Take(complete.HeaderRowCount).Sum(row => row.Height);
        double valueHeight = complete.Rows.Skip(complete.HeaderRowCount).Max(row => row.Height);
        var settings = report.Pages[0].Settings;
        settings.Width = headerWidth + valueWidth + settings.LeftMargin + settings.RightMargin + .001;
        settings.Height = headerHeight + valueHeight + settings.TopMargin + settings.BottomMargin + .001;
        Probe pagedProbe = verticalMetrics ? new VerticalProbe() : new Probe(); var layout = await Layout(report, pagedProbe);
        Assert.Equal(4, layout.Pages.Count); Assert.Equal(baselineProbe.Calls, pagedProbe.Calls);
        if (verticalMetrics) Assert.Equal(((VerticalProbe)baselineProbe).HeightCalls, ((VerticalProbe)pagedProbe).HeightCalls);
        foreach (var page in layout.Pages)
        {
            var component = Assert.Single(page.Bands.SelectMany(band => band.Components));
            var table = Assert.IsType<TableLayoutContent>(component.Content);
            Assert.Equal(3, table.Rows.Count); Assert.Equal(3, table.ColumnWidths.Count);
            Assert.Equal(headerWidth + valueWidth, component.Bounds.Width, 6);
            Assert.True(component.Bounds.Bottom <= settings.Height - settings.BottomMargin + .000001);
            Assert.Equal("corner [Rows.P]", table.Rows[0].Cells[0].Text);
            Assert.Equal(2, table.Rows[0].Cells[0].ColumnSpan); Assert.Equal(2, table.Rows[0].Cells[0].RowSpan);
        }
        Assert.Equal(new[] { 1d, 2d, 3d, 4d }, layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .SelectMany(component => Assert.IsType<TableLayoutContent>(component.Content).Rows).SelectMany(row => row.Cells)
            .Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    /// <summary>角色固定覆盖不受全局自动模式影响，超长合并文字不能改变固定的最后列/行。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task FixedRoleOverridesAndRowLimitsRoundTrip(TemplateFormat format)
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true; matrix.Width = 200;
        matrix.ColumnSizes!.RowHeaders[1].AutoSize = false; matrix.ColumnSizes.RowHeaders[1].Width = 12;
        matrix.Appearance!.Headers[1].AutoSize = false; matrix.Appearance.Headers[1].Height = 7;
        matrix.Appearance.Headers[0].RowHeaders[0].Text = "extra long corner\na\nb\nc\nd";
        matrix.Appearance.Detail.MinHeight = 9; matrix.Appearance.Detail.MaxHeight = 10;
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true }); matrix = Matrix(report);
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report)).Content);
        Assert.False(matrix.ColumnSizes!.RowHeaders[1].AutoSize); Assert.False(matrix.Appearance!.Headers[1].AutoSize);
        Assert.Equal(12, table.ColumnWidths[1]); Assert.Equal(7, table.Rows[1].Height);
        Assert.All(table.Rows.Skip(2), row => Assert.InRange(row.Height, 9, 10));
    }

    /// <summary>全局关闭时显式自动角色仍执行，固定其他行保持6毫米。</summary>
    [Fact]
    public async Task ExplicitAutomaticRoleWorksWithoutGlobalAutoSize()
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = false;
        matrix.ColumnSizes!.Detail.AutoSize = true; matrix.Appearance!.Detail.AutoSize = true;
        matrix.Appearance.Detail.MaxHeight = 3;
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report)).Content);
        Assert.Equal(3, table.ColumnWidths[2]); Assert.All(table.Rows.Take(2), row => Assert.Equal(6, row.Height));
        Assert.All(table.Rows.Skip(2), row => Assert.Equal(3, row.Height));
    }

    /// <summary>负值、非有限及上下限矛盾必须在运行前明确诊断。</summary>
    [Theory]
    [InlineData(-1d, 0d)] [InlineData(double.NaN, 0d)] [InlineData(9d, 8d)]
    public async Task InvalidRowLimitsAreRejected(double minimum, double maximum)
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true;
        matrix.Appearance!.Detail.MinHeight = minimum; matrix.Appearance.Detail.MaxHeight = maximum;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>固定角色关闭自动测量，但行高仍受限制，不能因为不进入自动管线而漏掉Min/Max。</summary>
    [Fact]
    public async Task FixedRowsStillRespectHeightLimitsWithoutMeasuring()
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = false;
        matrix.Appearance!.Detail.MinHeight = 9; matrix.Appearance.Detail.MaxHeight = 10;
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report, new RejectMeasurement())).Content);
        Assert.All(table.Rows.Skip(2), row => Assert.Equal(9, row.Height));
        Assert.Equal(6, matrix.Appearance.Detail.Height);
    }

    private static MatrixObject Matrix(ReportDocument report) => Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
    private static LayoutComponent Component(ReportLayoutDocument layout) => Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
    private static async Task<ReportDocument> Load()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        report.Pages[0].Settings.Height = 300; report.Pages[0].Settings.Width = 300; return report;
    }
    private static Task<ReportLayoutDocument> Layout(ReportDocument report, IReportTextMeasurer? measurer = null)
    {
        ReportExecutionContext context = new(); List<ReportDataRow> rows = []; int value = 0;
        foreach (string leaf in new[] { "leaf1", "leaf2" }) foreach (string column in new[] { "x", "y" })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = "p", ["Q"] = leaf, ["C1"] = "X", ["C2"] = column, ["V"] = ++value }));
        context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, TextMeasurer = measurer ?? new Probe(),
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
    private class Probe : IReportTextMeasurer
    {
        internal int Calls { get; private set; }
        public double MeasureWidth(string text, LayoutComponent style) { Calls++; return text.Length * 2; }
    }
    private sealed class RejectMeasurement : IReportTextMeasurer
    {
        public double MeasureWidth(string text, LayoutComponent style) => throw new InvalidOperationException("未开启时不能测量");
    }

    /// <summary>垂直指标真正参与自动行高及合并补差，不是只添加接口；固定源角色高度不修改。</summary>
    [Fact]
    public async Task TrueVerticalMetricsDetermineMatrixRowHeights()
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true;
        var provider = new VerticalProbe();
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report, provider)).Content);
        Assert.All(table.Rows, row => Assert.Equal(8, row.Height)); // 每格一行，真实7毫米行高+1毫米产品留白。
        Assert.True(provider.HeightCalls > 0); Assert.Equal(6, matrix.Appearance!.Detail.Height);
        matrix.Appearance.Headers[0].RowHeaders[0].Text = "a\nb\nc\nd";
        var withSpan = Assert.IsType<TableLayoutContent>(Component(await Layout(report, provider)).Content);
        Assert.Equal(8, withSpan.Rows[0].Height); Assert.Equal(21, withSpan.Rows[1].Height); // 合并格29毫米需求，仅末行补差。
    }

    private sealed class VerticalProbe : Probe, IReportFontMetricsProvider
    {
        internal int HeightCalls { get; private set; }
        public ReportFontMetrics MeasureFontMetrics(LayoutComponent style) { HeightCalls++; return new() { Ascent = 4, Descent = 2, Leading = 1 }; }
    }

    /// <summary>原生角区关闭自动换行时窄列不再产生补差，但显式换行仍参与真实行高。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CornerWrapControlsAutomaticHeightButKeepsExplicitLines(bool explicitLines)
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true;
        matrix.ColumnSizes!.RowHeaders[0].MaxWidth = 3; matrix.ColumnSizes.RowHeaders[1].MaxWidth = 3;
        var corner = matrix.Appearance!.Headers[0].RowHeaders[0]; corner.WordWrap = false;
        corner.Text = explicitLines ? "long first line\nlong second line\nlong third line" : "long first line";
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report, new VerticalProbe())).Content);
        Assert.False(table.Rows[0].Cells[0].WordWrap);
        Assert.Equal(explicitLines ? 22 : 16, table.Rows.Take(2).Sum(row => row.Height));
    }

    /// <summary>显式零留白不同于旧1毫米策略；非对称四边参与宽度与跨行补差，只改运行布局。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ExplicitCornerPaddingDeterminesMeasuredBounds(bool asymmetric)
    {
        var report = await Load(); var matrix = Matrix(report); matrix.AutoSize = true;
        var corner = matrix.Appearance!.Headers[0].RowHeaders[0]; corner.Text = "long corner"; corner.WordWrap = false;
        corner.Padding = asymmetric ? new() { Left = 2, Right = 3, Top = 12, Bottom = 8 } : new();
        var table = Assert.IsType<TableLayoutContent>(Component(await Layout(report, new VerticalProbe())).Content);
        Assert.Equal(asymmetric ? 27 : 22, table.ColumnWidths.Take(2).Sum(), 6);
        Assert.Equal(asymmetric ? 27 : 16, table.Rows.Take(2).Sum(row => row.Height), 6);
        Assert.NotSame(corner.Padding, table.Rows[0].Cells[0].Padding); Assert.Equal(6, matrix.Appearance.Headers[0].Height);
    }
}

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
    /// <summary>正文撑开纸面后，页脚底色和栏尾覆盖新的可印宽度，源纸型仍保留原始宽度。</summary>
    /// <returns>完成独立原件的读取和分页检查。</returns>
    [Fact]
    public async Task UnlimitedPageFooterUsesTheFinalBodyWidth()
    {
        const string source = """
            <Report><ReportPage Name="Paper" UnlimitedWidth="true" PaperWidth="120" LeftMargin="10" RightMargin="15">
              <ReportTitleBand Name="Header" Height="24"><TextObject Name="Title" Width="756" Height="24" Text="Wide"/></ReportTitleBand>
              <ColumnFooterBand Name="ColumnEnd" Height="15" Fill.Color="WhiteSmoke"/>
              <PageFooterBand Name="PageEnd" Height="20" Fill.Color="WhiteSmoke"/>
            </ReportPage></Report>
            """;
        using var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(source));
        var document = await new FrxReportTemplateSerializer().ReadAsync(stream, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(document, new());
        var page = Assert.Single(layout.Pages);
        Assert.Equal(120, document.Pages[0].Settings.Width, 4);
        Assert.True(page.Width > 220);
        foreach (var name in new[] { "PageEnd", "ColumnEnd" })
        {
            var band = Assert.Single(page.Bands, item => item.SourceName == name);
            Assert.Equal(page.Width - 25, band.Bounds.Width, 4);
        }
    }

    /// <summary>原生自动列按真实字形留出外伸空间。两层列标题不能挤占姓名列，额外折行不能吞掉末行。</summary>
    /// <returns>读取独立的原生矩阵并核对布局中的名称和视觉行。</returns>
    [Fact]
    public async Task NativeMatrixReservesTextOverhangBeforeHorizontalPagination()
    {
        const string template = """
            <Report><ReportPage Name="P"><ReportTitleBand Name="Title" Height="76">
              <MatrixObject Name="M" Width="160" Height="70" DataSource="Rows" AutoSize="true">
                <MatrixRows><Header Expression="[Rows.Q]" Totals="false"/></MatrixRows>
                <MatrixColumns><Header Expression="[Rows.C1]" Totals="false"/><Header Expression="[Rows.C2]" Totals="false"/></MatrixColumns>
                <MatrixCells><Cell Expression="[Rows.V]"/></MatrixCells>
                <TableColumn Width="80" AutoSize="true"/><TableColumn Width="80" AutoSize="true"/>
                <TableRow Height="22" AutoSize="true"><TableCell Font="Arial, 9pt" Text="Key" RowSpan="2"/><TableCell Font="Arial, 9pt" Text="[C1]" AllowExpressions="false"/></TableRow>
                <TableRow Height="22" AutoSize="true"><TableCell Font="Arial, 9pt"/><TableCell Font="Arial, 9pt" Text="[C2]" AllowExpressions="false"/></TableRow>
                <TableRow Height="22" AutoSize="true"><TableCell Font="Arial, 9pt" Text="[Q]" AllowExpressions="false"/><TableCell Font="Arial, 9pt" Text="[V]" AllowExpressions="false"/></TableRow>
              </MatrixObject>
            </ReportTitleBand></ReportPage></Report>
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(template));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
        var probe = new FrxLayout.LegacyMetricProbe();
        var component = Component(await Layout(report, probe));
        var table = Assert.IsType<TableLayoutContent>(component.Content);
        var key = table.Rows[^1].Cells[0];
        Assert.Equal("leaf2", key.Text);
        Assert.Equal(key.Text, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<string>>(key.MeasuredLines)));
        Assert.True(table.ColumnWidths[0] > probe.MeasureWidth(key.Text, TableCellStyleResolver.Resolve(component, key)) + 1);
        // 测量器的升降部合计为一 em。西文末行不重复计算外部行距，整块外伸为 1/8 em 和一个像素。
        double em = 9 * 25.4 / 72;
        Assert.Equal(em + em / 8 + LayoutUnitConverter.PixelsToMillimeters(3), table.Rows[^1].Height, 6);
        Assert.Equal(probe.MeasureWidth(key.Text, TableCellStyleResolver.Resolve(component, key)) * 1.03
            + em / 3 + LayoutUnitConverter.PixelsToMillimeters(5), table.ColumnWidths[0], 6);
    }

    /// <summary>阶梯分组折叠后保留原生按钮占高、成员标题自己的留白和排名内外两个不相交的小计。</summary>
    /// <returns>严格读取原生描述符并用正式布局器计算数据行和汇总列。</returns>
    [Fact]
    public async Task CollapsedRankingRetainsControlBoundsAndIndependentTotals()
    {
        const string amount = """<TableCell Font="Arial, 9pt" Text="[Sum([Rows.V])]"/>""";
        const string values = amount + amount + amount + amount + amount + amount;
        const string template = $"""
            <Report><ReportPage Name="P"><ReportTitleBand Name="Title" Height="156">
              <AdvMatrixObject Name="M" Width="380" Height="129" DataSource="Rows">
                <Columns>
                  <Descriptor DisplayText="Groups"><Descriptor Expression="[Rows.C1]"/></Descriptor>
                  <Descriptor DisplayText="Rank">
                    <Descriptor Expression="[Rows.C2]" Sort="Descending" Visible="false" VisibleToggledBy="RankToggle"
                      TopN.Count="1" TopN.Total.Name="Top" TopN.Others.Name="Rest" TopN.OthersTotal.Name="RestSum"/>
                    <Descriptor Name="Top" DisplayText="Total" Visible="false"/>
                    <Descriptor Name="Rest" Visible="false" VisibleToggledBy="RestToggle"/>
                    <Descriptor Name="RestSum" DisplayText="Other ([M.ItemCount])"/>
                  </Descriptor>
                  <Descriptor DisplayText="Total"/>
                </Columns>
                <Rows>
                  <Descriptor Expression="[Rows.P]" DisplayText="[Rows.P] ([M.ItemCount])" Stepped="true">
                    <Descriptor Expression="[Rows.Q]" DisplayText="[M.RowNo]. [Rows.Q]" Visible="false" VisibleToggledBy="GroupToggle"/>
                  </Descriptor>
                  <Descriptor DisplayText="Total"/>
                </Rows>
                <TableColumn Width="80"/><TableColumn Width="50" AutoSize="true"/><TableColumn Width="50"/>
                <TableColumn Width="50"/><TableColumn Width="50"/><TableColumn Width="50"/><TableColumn Width="50" AutoSize="true"/>
                <TableRow Height="25">
                  <TableCell/><TableCell Font="Arial, 9pt" Text="Groups" Padding="17,1,2,1"/>
                  <TableCell Text="Rank" Fill.Color="16, 32, 48"><MatrixCollapseButton Name="RankToggle" Width="17" Height="25" Dock="Left"/></TableCell>
                  <TableCell/><TableCell/><TableCell/><TableCell Text="Total" Font="Arial, 9pt"/>
                </TableRow>
                <TableRow Height="25">
                  <TableCell/><TableCell Font="Arial, 9pt" Text="[Rows.C1]" Padding="3,1,3,1" Fill.Color="32, 48, 64"/>
                  <TableCell Fill.Color="16, 32, 48"/><TableCell Fill.Color="16, 32, 48"/><TableCell Fill.Color="16, 32, 48"/>
                  <TableCell Fill.Color="16, 32, 48" Padding="24,1,5,1"><MatrixCollapseButton Name="RestToggle" Width="24" Height="25" Dock="Left"/></TableCell><TableCell/>
                </TableRow>
                <TableRow Height="34" AutoSize="true">
                  <TableCell Font="Arial, 9pt" Text="[Rows.P]"><MatrixCollapseButton Name="GroupToggle" Width="17" Top="2" Height="29" Dock="Left"/></TableCell>{values}
                </TableRow>
                <TableRow Height="20" AutoSize="true"><TableCell Font="Arial, 9pt" Text="[Rows.Q]"/>{values}</TableRow>
                <TableRow Height="25"><TableCell Font="Arial, 9pt" Text="Total"/>{values}</TableRow>
              </AdvMatrixObject>
            </ReportTitleBand></ReportPage></Report>
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(template));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
        var matrix = Matrix(report);
        Assert.Equal(3 / 3.78, matrix.Appearance!.Headers[0].Detail.Padding!.Left, 6);
        Assert.Equal(31 / 3.78, matrix.Appearance.Subtotals[0].MinHeight, 6);
        var advanced = Assert.IsType<MatrixAdvancedOptions>(matrix.Advanced);
        var indent = Assert.IsType<ReportPadding>(advanced.OtherHeaderPadding);
        Assert.Equal("#102030", advanced.SecondaryHeaderBackground);
        Assert.Equal(24 / 3.78, indent.Left, 6);
        Assert.NotSame(indent, advanced.Clone().OtherHeaderPadding);
        var grid = Assert.IsType<TableLayoutContent>(Component(await Layout(report, new FrxLayout.LegacyMetricProbe())).Content);
        var preview = Assert.IsType<TableLayoutContent>(Component(await Layout(report, new FrxLayout.LegacyMetricProbe(), new MatrixPreviewState())).Content);
        Assert.StartsWith("▸ ", preview.Rows[1].Cells[^1].Text);
        Assert.Equal(5 / 3.78, preview.Rows[1].Cells[^1].Padding!.Right, 6);
        Assert.Equal(grid.ColumnWidths[^2], preview.ColumnWidths[^2], 6);
        Assert.Equal(24 / 3.78, indent.Left, 6);
        Assert.Equal(2, grid.HeaderRowCount);
        Assert.Equal(25 / 3.78, grid.Rows[0].Height, 6);
        Assert.Equal(31 / 3.78, grid.Rows[2].Height, 6);
        Assert.Equal("#203040", grid.Rows[0].Cells[1].Background);
        Assert.Equal("#102030", grid.Rows[0].Cells[2].Background);
        Assert.NotEqual("#102030", grid.Rows[0].Cells[^1].Background);
        Assert.Equal(new string?[] { "#203040", "#102030", "#102030" }, grid.Rows[1].Cells.Select(cell => cell.Background));
        Assert.DoesNotContain(grid.Rows.Skip(2).SelectMany(row => row.Cells), cell => cell.Background == "#102030");
        // 未指定 Excel 数字格式时 NumericValue 留空，分别核对矩阵实际聚合值与打印文字。
        var totals = grid.Rows[^1].Cells.Skip(1).ToArray();
        Assert.Equal(new double?[] { 10, 6, 4, 10 }, totals.Select(cell => cell.MatrixAggregateValue));
        Assert.Equal(new[] { "10", "6", "4", "10" }, totals.Select(cell => cell.Text));
        foreach (var serializer in new IReportTemplateSerializer[] { new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer() })
        {
            using var saved = new MemoryStream();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            var reopened = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
            Assert.Equal("#102030", Matrix(reopened).Advanced!.SecondaryHeaderBackground);
            Assert.Equal(5 / 3.78, Matrix(reopened).Advanced!.OtherHeaderPadding!.Right, 6);
        }
    }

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
    private static Task<ReportLayoutDocument> Layout(ReportDocument report, IReportTextMeasurer? measurer = null, MatrixPreviewState? preview = null)
    {
        ReportExecutionContext context = new(); List<ReportDataRow> rows = []; int value = 0;
        foreach (string leaf in new[] { "leaf1", "leaf2" }) foreach (string column in new[] { "x", "y" })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = "p", ["Q"] = leaf, ["C1"] = "X", ["C2"] = column, ["V"] = ++value }));
        context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, TextMeasurer = measurer ?? new Probe(), MatrixPreview = preview,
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

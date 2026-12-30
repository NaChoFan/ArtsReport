using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Tables;

/// <summary>用独立的小型表格验证声明式构建、上下文恢复与未知脚本拒绝。测试不执行脚本方法或访问外部数据。</summary>
public sealed class ManualTableLayoutTests
{
    private const string RowBody = """
        DataSourceBase rows = Report.GetDataSource("Stock");
        rows.Init();
        Grid.PrintRow(0); Grid.PrintColumns();
        while (rows.HasMoreRows) {
            Grid.PrintRow(1); Grid.PrintColumns();
            rows.Next();
        }
        Grid.PrintRow(2); Grid.PrintColumns();
        """;

    private const string Grid = """
        <TableColumn Width="151.2"/>
        <TableRow Height="18.9"><TableCell Name="Title" Text="库存"/></TableRow>
        <TableRow Height="18.9"><TableCell Name="Qty" Text="[Stock.Qty]"/></TableRow>
        <TableRow Height="18.9"><TableCell Name="Total" Text="[Sum(Qty)]"/></TableRow>
        """;

    /// <summary>缩放后单独占行的普通词间空格归入前行，显式换行、空格行和不换行空格不发生变化。</summary>
    [Fact]
    public void ShrunkFieldColumnsKeepExplicitBreaksWithoutExtraSpaceRows()
    {
        const string text = "West   Bay\r\n \nNorth\u00a0End";
        var lines = TableCellTextMeasurement.JoinWrappedSpaces(text,
            ["West", " ", "  ", "Bay", " ", "North", "\u00a0", "End"]);
        Assert.Equal(["West   ", "Bay", " ", "North", "\u00a0", "End"], lines);
    }

    /// <summary>动态列在计算页宽比例前已包含原生外伸量。收窄时冻结的文字按单词折行，行高取最终行数。</summary>
    /// <param name="fit">是否注册按页宽等比缩窄的回调。</param>
    /// <returns>用长短两列验证准备结果，测试不依赖本机字体。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FittingDynamicColumnsRecalculatesWrappedRows(bool fit)
    {
        const string body = """
            DataSourceBase rows = Report.GetDataSource("Stock");
            rows.Init();
            int count = rows.Columns.Count;
            Grid.PrintRow(0);
            for (int index = 0; index < count; index++) {
                Title.Text = rows.Columns[index].Alias;
                Grid.PrintColumn(0);
            }
            while (rows.HasMoreRows) {
                Grid.PrintRow(1);
                for (int index = 0; index < count; index++) {
                    ValueCell.Text = rows[rows.Columns[index]].ToString();
                    Grid.PrintColumn(0);
                }
                rows.Next();
            }
            Grid.ResultTable.AfterCalcBounds += new EventHandler(Fit);
            }
            private void Fit(object sender, EventArgs e) {
                TableResult result = sender as TableResult;
                float width = result.Width;
                float page = Engine.PageWidth;
                if (width > page) {
                    float ratio = page / width;
                    foreach (TableColumn col in result.Columns) {
                        col.AutoSize = false;
                        col.Width *= ratio;
                    }
                    result.CalcHeight();
                }
            """;
        const string grid = """
            <TableColumn Width="94.5" AutoSize="true"/>
            <TableRow Height="18.9" AutoSize="true"><TableCell Name="Title" Text="列名"/></TableRow>
            <TableRow Height="18.9" AutoSize="true"><TableCell Name="ValueCell" Text="内容"/></TableRow>
            """;
        var report = await ReadAsync(fit ? body : body[..body.IndexOf("Grid.ResultTable", StringComparison.Ordinal)], grid);
        string description = fit ? string.Join(" ", Enumerable.Repeat("LongDescription", 20)) : "LongDescription";
        var options = new ReportLayoutOptions { TextMeasurer = new FrxLayout.LegacyMetricProbe() };
        options.ExecutionContext.SetTable(new ReportDataTable("Stock",
            [new ReportDataRow(new Dictionary<string, object?> { ["Qty"] = 12, ["Tag"] = description })]));
        var table = Assert.Single(Tables(await new ReportLayoutEngine().LayoutAsync(report, options)));
        Assert.Equal(2, table.ColumnWidths.Count);
        Assert.True(table.ColumnWidths[1] > table.ColumnWidths[0]);
        var row = table.Rows[1];
        var cell = row.Cells[1];
        Assert.NotNull(cell.MeasuredLines);
        if (!fit)
        {
            Assert.Equal(description, Assert.Single(cell.MeasuredLines));
            double bare = new FrxLayout.LegacyMetricProbe().MeasureWidth(description, new LayoutComponent { FontSize = cell.FontSize });
            Assert.True(table.ColumnWidths[1] > bare + 1);
            return;
        }
        Assert.True(cell.MeasuredLines.Count >= 3);
        Assert.Equal(description, string.Concat(cell.MeasuredLines));
        Assert.All(cell.MeasuredLines.SkipLast(1), line => Assert.EndsWith(" ", line));
        Assert.True(row.Height >= cell.MeasuredLines.Count * cell.MeasuredLineHeight);
    }

    /// <summary>验证往返后每条数据独立求值，合计使用该组实际记录，模板仍只有三行。</summary>
    [Fact]
    public async Task RepeatRowsAndSumSurviveRoundTrip()
    {
        var report = await ReadAsync(RowBody, Grid);
        using MemoryStream output = new();
        var serializer = new FrxReportTemplateSerializer();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        report = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        var options = Options(5, 7, 11);
        var original = options.EvaluateExpression;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var table = Assert.Single(Tables(layout));
        Assert.Equal(new[] { "库存", "5", "7", "11", "23" }, table.Rows.Select(row => row.Cells.Single().Text));
        Assert.Equal(3, Assert.IsType<TableObject>(report.Pages.Single().Bands.Single().Components.Single()).Rows.Count);
        Assert.Same(original, options.EvaluateExpression);
        Assert.Null(options.ExecutionContext.CurrentDataSourceName);
    }

    /// <summary>已提供但没有记录的数据源仍应输出表头和零合计，未授权或根本未提供的行源必须另行报错。</summary>
    [Fact]
    public async Task EmptyTableIsDifferentFromMissingSource()
    {
        var report = await ReadAsync(RowBody, Grid);
        var engine = new ReportLayoutEngine();
        var table = Assert.Single(Tables(await engine.LayoutAsync(report, Options())));
        Assert.Equal(new[] { "库存", "0" }, table.Rows.Select(row => row.Cells.Single().Text));
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => engine.LayoutAsync(report, new()));
        Assert.Contains("Stock", error.Message);
    }

    /// <summary>行、列或格名已经被编辑删除时不能输出错误的设计值。</summary>
    /// <param name="oldText">原有效声明中的局部字符串。</param>
    /// <param name="newText">替换后的无效语句或引用。</param>
    [Theory]
    [InlineData("PrintRow(1)", "PrintRow(80)")]
    [InlineData("Sum(Qty)", "Sum(RemovedCell)")]
    public async Task InvalidDesignReferencesRejectLayout(string oldText, string newText)
    {
        var report = await ReadAsync(RowBody.Replace(oldText, newText, StringComparison.Ordinal), Grid.Replace(oldText, newText, StringComparison.Ordinal));
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, Options(2)));
        Assert.Contains("ManualBuild", error.Message);
    }

    /// <summary>按列展开、强制换页与固定首列同时启用时，每一页都保留标题，计数覆盖全部记录。</summary>
    [Fact]
    public async Task ColumnBreakUsesCurrentRecordAndKeepsTotal()
    {
        const string body = """
            DataSourceBase rows = Report.GetDataSource("Stock");
            rows.Init();
            Grid.PrintColumn(0); Grid.PrintRows();
            while (rows.HasMoreRows) {
                if (((String)Report.GetColumnValue("Stock.Tag")) == "分隔") { Grid.PageBreak(); }
                Grid.PrintColumn(1); Grid.PrintRows();
                rows.Next();
            }
            Grid.PrintColumn(2); Grid.PrintRows();
            """;
        const string columns = """
            <TableColumn Width="75.6"/><TableColumn Width="75.6"/><TableColumn Width="75.6"/>
            <TableRow Height="18.9"><TableCell Text="标题"/><TableCell Name="Amount" Text="[Stock.Qty]"/><TableCell Text="计数 [Count(Amount)]"/></TableRow>
            """;
        var report = await ReadAsync(body, columns, "FixedColumns='1'");
        var layout = await new ReportLayoutEngine().LayoutAsync(report, Options(5, 7, 11));
        Assert.Equal(2, layout.Pages.Count);
        var parts = Tables(layout);
        Assert.Equal(new[] { "标题", "5" }, parts[0].Rows.Single().Cells.Select(cell => cell.Text));
        Assert.Equal(new[] { "标题", "7", "11", "计数 3" }, parts[1].Rows.Single().Cells.Select(cell => cell.Text));
    }

    /// <summary>按列展开时在同一页依次竖排横向面板，实际间距取自往返保存的毫米值。</summary>
    [Fact]
    public async Task WrappedPanelsRespectGapAndRepeatLeftHeader()
    {
        const string columns = """
            <TableColumn Width="75.6"/><TableColumn Width="302.4"/><TableColumn Width="75.6"/>
            <TableRow Height="18.9"><TableCell Text="标题"/><TableCell Name="Qty" Text="[Stock.Qty]"/><TableCell Text="[Count(Qty)]"/></TableRow>
            """;
        string body = RowBody.Replace("PrintColumns()", "PrintRows()", StringComparison.Ordinal)
            .Replace("PrintRow(", "PrintColumn(", StringComparison.Ordinal);
        var report = await ReadAsync(body, columns, "FixedColumns='1' Layout='Wrapped' WrappedGap='18.9'");
        var serializer = new FrxReportTemplateSerializer();
        using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        report = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, Options(1, 2, 3));
        var components = Assert.Single(layout.Pages).Bands.SelectMany(band => band.Components).ToList();
        Assert.Equal(2, components.Count);
        Assert.Equal(5, components[1].Bounds.Top - components[0].Bounds.Bottom, 5);
        Assert.All(Tables(layout), part => Assert.Equal("标题", part.Rows.Single().Cells[0].Text));
    }

    /// <summary>双轴重复的合并列覆盖每组内的各次重复，不吞掉下一组同名标题。</summary>
    [Fact]
    public async Task RepeatedHeaderSpanEndsAtNextColumnGroup()
    {
        const string body = """
            int[] columns = new int[] { 0, 0, 1, 0, 0, 0, 1 };
            int[] rows = new int[] { 0, 1, 1 };
            foreach (int r in rows) {
                Grid.PrintRow(r);
                foreach (int c in columns) { Grid.PrintColumn(c); }
            }
            """;
        const string columns = """
            <TableColumn Width="37.8"/><TableColumn Width="37.8"/>
            <TableRow><TableCell Text="年度" ColSpan="2"/><TableCell/></TableRow>
            <TableRow><TableCell Text="月份"/><TableCell Text="总计"/></TableRow>
            """;
        var layout = await new ReportLayoutEngine().LayoutAsync(await ReadAsync(body, columns), new());
        var table = Assert.Single(Tables(layout));
        Assert.Equal(new[] { 3, 4 }, table.Rows[0].Cells.Select(cell => cell.ColumnSpan));
        Assert.Equal(new[] { 2, 7, 7 }, table.Rows.Select(row => row.Cells.Count));
    }

    /// <summary>未知内容、额外副作用和错误目标均不可忽略，且不能在导入后修改脚本绕过二次核对。</summary>
    /// <param name="extra">追加到已匹配正文之后的语句。</param>
    [Theory]
    [InlineData("Other.PrintRow(1); Other.PrintColumns();")]
    [InlineData("System.Console.WriteLine(42);")]
    [InlineData("while (true) { }")]
    [InlineData("} private void Another(object sender, EventArgs e) {")]
    [InlineData("#if false\nReport.Abort();\n#endif\n")]
    public async Task UnknownStatementsAreRejectedEvenAfterSuccessfulImport(string extra)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(RowBody + extra, Grid));
        Assert.Contains("FRX_TABLE_MANUAL_BUILD_UNSUPPORTED", error.Message);
        var report = await ReadAsync(RowBody, Grid);
        report.ScriptCode = report.ScriptCode.Replace("rows.Next();", "rows.Next();" + extra, StringComparison.Ordinal);
        var failure = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, Options(1)));
        Assert.Contains("ManualBuild", failure.Message);
    }

    /// <summary>准备独立记录，故意用第二条数据触发条件分页，验证不读取首行代替当前列。</summary>
    /// <param name="values">用于验证重复和合计的整数记录。</param>
    /// <returns>仅读取本次当前行的最小运行上下文。</returns>
    private static ReportLayoutOptions Options(params int[] values)
    {
        var options = new ReportLayoutOptions { EvaluateExpression = (_, context) => context.CurrentRow?.Get("Qty") };
        options.ExecutionContext.SetTable(new ReportDataTable("Stock", values.Select((value, index) => new ReportDataRow(
            new Dictionary<string, object?> { ["Qty"] = value, ["Tag"] = index == 1 ? "分隔" : "" }))));
        return options;
    }

    /// <summary>按实际输出顺序收集表格片段，忽略附属子对象。</summary>
    /// <param name="layout">已完成分页的文档。</param>
    /// <returns>各页上已冻结的表格内容。</returns>
    private static List<TableLayoutContent> Tables(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(component => component.Content).OfType<TableLayoutContent>().ToList();

    /// <summary>通过严格 FRX 路径加载合成表格，确保没有静默忽略未知命令。</summary>
    /// <param name="body">表格事件的声明式内容。</param>
    /// <param name="grid">表格设计行列。</param>
    /// <param name="attributes">可选的分页属性。</param>
    /// <returns>可进行三格式读写及布局的报表模型。</returns>
    private static async Task<ReportDocument> ReadAsync(string body, string grid, string attributes = "")
    {
        string xml = $$"""
            <Report>
              <ScriptText><![CDATA[namespace FastReport { public class ReportScript {
                private void Build(object sender, EventArgs e) {
            {{body}}
                }
              } }]]></ScriptText>
              <Dictionary><TableDataSource Name="Stock" Enabled="true"><Column Name="Qty"/><Column Name="Tag"/></TableDataSource></Dictionary>
              <ReportPage><DataBand Height="75.6"><TableObject Name="Grid" Width="226.8" Height="56.7" ManualBuildEvent="Build" {{attributes}}>
                {{grid}}
              </TableObject></DataBand></ReportPage>
            </Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
}

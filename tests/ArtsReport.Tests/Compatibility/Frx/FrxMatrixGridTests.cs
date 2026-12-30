using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>使用自建物理表格原型检查单轴矩阵、矩阵标题及多指标在设计保存、重开和布局后的行为。</summary>
public sealed class FrxMatrixGridTests
{
    /// <summary>核对不同方向下各自的标题、货币格式、物理列宽、行列合计和交叉总计。</summary>
    /// <param name="across">横向并排或纵向交错排列。</param>
    /// <param name="format">使用设计器支持的三种模板格式分别重开。</param>
    /// <returns>完成实际序列化、聚合和最终表格布局断言的任务。</returns>
    [Theory]
    [InlineData(true, "frx")]
    [InlineData(false, "frx")]
    [InlineData(true, "json")]
    [InlineData(false, "json")]
    [InlineData(true, "xml")]
    [InlineData(false, "xml")]
    public async Task ReopenedMatrixKeepsBothMeasures(bool across, string format)
    {
        var rows = across ? """
            <TableRow Height="22"><TableCell Text="门店" RowSpan="2"/><TableCell ColSpan="2"/><TableCell/><TableCell Text="全部" ColSpan="2"/><TableCell/></TableRow>
            <TableRow Height="22"><TableCell/><TableCell Text="数量"/><TableCell Text="销售额"/><TableCell Text="数量"/><TableCell Text="销售额"/></TableRow>
            <TableRow Height="22"><TableCell/><TableCell/><TableCell Format="Currency" Format.DecimalDigits="2"/><TableCell/><TableCell/></TableRow>
            <TableRow Height="22"><TableCell Text="全部"/><TableCell/><TableCell/><TableCell/><TableCell/></TableRow>
            """ : """
            <TableRow Height="22"><TableCell Text="门店"/><TableCell Text="类别"/><TableCell/><TableCell Text="全部"/></TableRow>
            <TableRow Height="22"><TableCell RowSpan="2"/><TableCell Text="数量"/><TableCell/><TableCell/></TableRow>
            <TableRow Height="22"><TableCell/><TableCell Text="销售额"/><TableCell Format="Currency" Format.DecimalDigits="2"/><TableCell/></TableRow>
            <TableRow Height="22"><TableCell Text="全部" RowSpan="2"/><TableCell Text="数量"/><TableCell/><TableCell/></TableRow>
            <TableRow Height="22"><TableCell/><TableCell Text="销售额"/><TableCell/><TableCell/></TableRow>
            """;
        var xml = $"""
            <MatrixObject Name="Totals" DataSource="Sales" AutoSize="false" CellsSideBySide="{across}">
              <MatrixRows><Header Expression="[Sales.Shop]"/></MatrixRows>
              <MatrixColumns><Header Expression="[Sales.Year]"/></MatrixColumns>
              <MatrixCells><Cell Expression="[Sales.Qty]"/><Cell Expression="[Sales.Amount]"/></MatrixCells>
              <TableColumn Width="90"/><TableColumn Width="45"/><TableColumn Width="64"/><TableColumn Width="51"/>
              {(across ? "<TableColumn Width='77'/>" : "")}
              {rows}
            </MatrixObject>
            """;
        var table = await ReopenAndPrepareAsync(xml, format);
        if (across)
        {
            Assert.Equal(7, table.ColumnWidths.Count);
            Assert.Equal(77 / 3.78, table.ColumnWidths[^1], 6);
            Assert.Equal(2, table.Rows[0].Cells[0].RowSpan);
            Assert.Equal(2, table.Rows[0].Cells[1].ColumnSpan);
            Assert.Equal(new[] { "数量", "销售额", "数量", "销售额", "数量", "销售额" }, table.Rows[1].Cells.Select(cell => cell.Text));
            Assert.Equal("6", table.Rows[^1].Cells[^2].Text);
            Assert.Equal(30d, table.Rows[^1].Cells[^1].NumericValue);
        }
        else
        {
            Assert.Equal(5, table.ColumnWidths.Count);
            Assert.Equal(45 / 3.78, table.ColumnWidths[1], 6);
            Assert.Equal("类别", table.Rows[0].Cells[1].Text);
            Assert.Equal(2, table.Rows[1].Cells[0].RowSpan);
            Assert.Equal("销售额", table.Rows[^1].Cells[0].Text);
            Assert.Equal("6", table.Rows[^2].Cells[^1].Text);
            Assert.Equal(30d, table.Rows[^1].Cells[^1].NumericValue);
        }
    }

    /// <summary>空轴产生一个分组，禁止生成重复合计或将设计器的拖放提示打印到报表中。</summary>
    /// <param name="emptyRows">行轴或列轴为空。</param>
    /// <returns>检查标题、可见数据和最终网格大小的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyAxisGroupsAllRecordsOnce(bool emptyRows)
    {
        var axes = emptyRows ? """
            <MatrixRows/><MatrixColumns><Header Expression="[Sales.Year]"/></MatrixColumns>
            """ : """
            <MatrixRows><Header Expression="[Sales.Shop]"/></MatrixRows><MatrixColumns/>
            """;
        var grid = emptyRows ? """
            <TableColumn Width="70"/><TableColumn Width="60"/><TableColumn Width="50"/>
            <TableRow Height="20"><TableCell/><TableCell Text="成交金额" ColSpan="2" Fill.Color="Red"/><TableCell/></TableRow>
            <TableRow Height="20"><TableCell/><TableCell/><TableCell Text="合计"/></TableRow>
            <TableRow Height="20"><TableCell Text="拖到这里"/><TableCell/><TableCell/></TableRow>
            """ : """
            <TableColumn Width="70"/><TableColumn Width="60"/>
            <TableRow Height="20"><TableCell Text="门店"/><TableCell Text="成交金额"/></TableRow>
            <TableRow Visible="false"><TableCell/><TableCell Text="拖到这里"/></TableRow>
            <TableRow Height="20"><TableCell/><TableCell/></TableRow>
            <TableRow Height="20"><TableCell Text="合计"/><TableCell/></TableRow>
            """;
        var table = await ReopenAndPrepareAsync($"""
            <MatrixObject Name="ByGroup" DataSource="Sales" ShowTitle="true" AutoSize="false">
              {axes}<MatrixCells><Cell Expression="[Sales.Amount]"/></MatrixCells>{grid}
            </MatrixObject>
            """, "frx");
        Assert.Equal(emptyRows ? 4 : 2, table.ColumnWidths.Count);
        Assert.Equal(emptyRows ? 3 : 4, table.Rows.Count);
        Assert.Equal("成交金额", table.Rows[0].Cells[1].Text);
        if (emptyRows)
        {
            Assert.Equal(3, table.Rows[0].Cells[1].ColumnSpan);
            Assert.Equal("#ff0000", table.Rows[0].Cells[1].Background);
        }
        Assert.DoesNotContain(table.Rows.SelectMany(row => row.Cells), cell => cell.Text.Contains("拖到这里"));
        Assert.Equal("30", table.Rows[^1].Cells[^1].Text);
    }

    /// <summary>同一主指标的附加列从未格式化的动态列求差额和比率。空交叉格不能按零处理。</summary>
    /// <param name="format">保存并重开的模板格式。</param>
    /// <param name="current">选取目标列的原生函数调用。</param>
    /// <param name="previous">选取基准列的原生函数调用。</param>
    /// <returns>核对明细比较、空缺值及按总计计算的比率。</returns>
    [Theory]
    [InlineData("frx", "NextColumn(Sum([Sales.Amount]))", "FirstColumn()")]
    [InlineData("xml", "LastColumn(Sum([Sales.Amount]))", "PreviousColumn()")]
    [InlineData("json", "SpecificColumn(2025, Sum([Sales.Amount]))", "SpecificColumn(2024)")]
    public async Task ComparedColumnsUseUnroundedValues(string format, string current, string previous)
    {
        string values = $"""
            <TableCell Text="[Sum([Sales.Amount])]" AllowExpressions="false"/>
            <TableCell Text="[{current} - {previous}]" AllowExpressions="false"/>
            <TableCell Text="[{current} / {previous}]" AllowExpressions="false" Format="Percent" Format.DecimalDigits="2"/>
            """;
        var grid = await ReopenAndPrepareAsync($"""
            <AdvMatrixObject Name="Compare" DataSource="Sales" AutoSize="false">
              <Rows><Descriptor Expression="[Sales.Shop]"/><Descriptor DisplayText="合计"/></Rows>
              <Columns><Descriptor Expression="[Sales.Year]"/><Descriptor DisplayText="增减"/><Descriptor DisplayText="比率"/></Columns>
              <TableColumn Width="80"/><TableColumn Width="90"/><TableColumn Width="80"/><TableColumn Width="95"/>
              <TableRow Height="25"><TableCell Text="门店"/><TableCell/><TableCell Text="增减"/><TableCell Text="比率"/></TableRow>
              <TableRow Height="25"><TableCell/>{values}</TableRow>
              <TableRow Height="25"><TableCell Text="合计"/>{values}</TableRow>
            </AdvMatrixObject>
            """, format);
        Assert.Equal(5, grid.ColumnWidths.Count);
        Assert.Equal("增减", grid.Rows[0].Cells[^2].Text);
        Assert.Equal(-4d, grid.Rows[1].Cells[^2].NumericValue);
        Assert.Equal(10d / 14, grid.Rows[1].Cells[^1].NumericValue);
        Assert.Equal(string.Empty, grid.Rows[2].Cells[^1].Text);
        Assert.Equal(2d, grid.Rows[^1].Cells[^2].NumericValue);
        Assert.Equal(16d / 14, grid.Rows[^1].Cells[^1].NumericValue);
    }

    /// <summary>列轴只读取一次，父组合计排在该组所有月份的前面。原始月份按数字升序，名称按运行文化显示。</summary>
    /// <returns>核对两层阶梯标题、各级汇总值和模板保存结果。</returns>
    [Fact]
    public async Task SteppedGroupsPrecedeTheirChildren()
    {
        const string values = """<TableCell Text="[Sum([Sales.Amount])]" AllowExpressions="false"/><TableCell Text="[Sum([Sales.Amount])]" AllowExpressions="false"/>""";
        var table = await ReopenAndPrepareAsync($"""
            <AdvMatrixObject Name="Tree" DataSource="Sales" AutoSize="false">
              <Rows>
                <Descriptor Expression="[Sales.Year]" Stepped="true">
                  <Descriptor Expression="[Sales.Month]" DisplayText="[MonthName([Sales.Month])]"/>
                </Descriptor>
                <Descriptor DisplayText="合计"/>
              </Rows>
              <Columns><Descriptor Expression="[Sales.Shop]"/><Descriptor DisplayText="全部"/></Columns>
              <TableColumn Width="100"/><TableColumn Width="50"/><TableColumn Width="60"/>
              <TableRow Height="20"><TableCell Text="年月"/><TableCell/><TableCell Text="全部"/></TableRow>
              <TableRow Height="20"><TableCell/>{values}</TableRow>
              <TableRow Height="20"><TableCell/>{values}</TableRow>
              <TableRow Height="20"><TableCell Text="合计"/>{values}</TableRow>
            </AdvMatrixObject>
            """, "frx");
        Assert.Equal(1, table.HeaderColumnCount);
        Assert.Equal(4, table.ColumnWidths.Count);
        Assert.Equal("2024", table.Rows[1].Cells[0].Text);
        Assert.Equal("2025", table.Rows[3].Cells[0].Text);
        Assert.Equal("16", table.Rows[3].Cells[^1].Text);
        Assert.Equal(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(1), table.Rows[4].Cells[0].Text);
        Assert.Equal("30", table.Rows[^1].Cells[^1].Text);
    }

    /// <summary>省略的行高只能在总高度一致时还原，字段图片必须在排序后的每个行列标题中取各自分组的值。</summary>
    /// <param name="paged">缩小纸面后每页只能容纳一行一列明细，先重复同一行的门店图片，后切换行。</param>
    /// <returns>严格读取、重开和标题图片布局检查。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixedGridPicturesUseGroupRows(bool paged)
    {
        string paper = paged ? """PaperWidth="70" PaperHeight="33" LeftMargin="10" RightMargin="10" TopMargin="10" BottomMargin="10" """ : "";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($$"""
            <Report><ReportPage Name="P" {{paper}}><ReportTitleBand Name="Head" Height="47.25">
            <MatrixObject Name="Photo" DataSource="Sales" AutoSize="false" ArtsReport.HorizontalPagination="true" Height="47.25" Width="180">
              <MatrixRows><Header Expression="[Sales.Shop]" Totals="false"/></MatrixRows>
              <MatrixColumns><Header Expression="[Sales.Year]" Totals="false"/></MatrixColumns>
              <MatrixCells><Cell Expression="[Sales.Qty]"/></MatrixCells>
              <TableColumn Width="90"/><TableColumn Width="90"/>
              <TableRow Height="28.35"><TableCell/><TableCell><PictureObject Name="YearPhoto" Width="9" Height="9" DataColumn="Sales.Photo"/></TableCell></TableRow>
              <TableRow><TableCell><PictureObject Name="ShopPhoto" Width="9" Height="9" DataColumn="Sales.Photo"/></TableCell><TableCell/></TableRow>
            </MatrixObject></ReportTitleBand></ReportPage></Report>
            """));
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true });
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(reopened.Pages[0].Bands[0].Components[0]);
        Assert.Equal(5, matrix.Appearance!.Detail.Height, 6);
        var context = new ReportExecutionContext();
        context.SetTable(new("Sales", new[] { ("B", 2025, "second"), ("A", 2024, "first") }.Select(item =>
            new ReportDataRow(new Dictionary<string, object?>
            {
                ["Shop"] = item.Item1, ["Year"] = item.Item2, ["Photo"] = item.Item3, ["Qty"] = 1,
            }))));
        var evaluator = new BasicReportExpressionEvaluator();
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }),
        });
        var pictures = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(component => component.IsTableCellComponent).Select(component => Assert.IsType<PictureLayoutContent>(component.Content));
        Assert.Equal(paged ? 4 : 1, layout.Pages.Count);
        string[] expected = paged ? ["first", "first", "second", "first", "first", "second", "second", "second"]
                                  : ["first", "second", "first", "second"];
        Assert.Equal(expected, pictures.Select(item => item.Source));
        Assert.Null(context.CurrentRow);
    }

    /// <summary>函数名不能替代函数体检查。仅完整的逐项累加可转内置求和，修改初值后必须继续拒绝。</summary>
    /// <param name="initial">列表累加的起始值。</param>
    /// <param name="supported">是否与内置求和语义一致。</param>
    /// <returns>检查宽松诊断、聚合类型和严格拒绝。</returns>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task ListSumRequiresCompleteBody(int initial, bool supported)
    {
        string code = "using System.Collections.Generic; namespace FastReport { public class ReportScript { " +
            "public object Calculate(List<dynamic> numbers) { dynamic sum = " + initial +
            "; foreach(dynamic number in numbers) sum += number; return sum; } } }";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($"""
            <Report><ScriptText><![CDATA[{code}]]></ScriptText><ReportPage Name="P"><ReportTitleBand Name="Head" Height="150">
            <AdvMatrixObject Name="Measure" DataSource="Sales" AutoSize="false">
              <Rows><Descriptor Expression="[Sales.Shop]"/></Rows><Columns><Descriptor Expression="[Sales.Year]"/></Columns>
              <TableColumn Width="90"/><TableColumn Width="90"/>
              <TableRow Height="20"><TableCell/><TableCell/></TableRow>
              <TableRow Height="20"><TableCell/><TableCell Text="[Calculate([Sales.Qty])]"/></TableRow>
            </AdvMatrixObject></ReportTitleBand></ReportPage></Report>
            """));
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions();
        var report = await serializer.ReadAsync(stream, options);
        Assert.Contains(options.Diagnostics, issue => issue.Code == (supported ? "FRX_ADVMATRIX_STATIC_SUM" : "FRX_ADVMATRIX_MEASURE_UNSUPPORTED"));
        var matrix = report.Pages[0].Bands[0].Components.OfType<MatrixObject>().SingleOrDefault();
        if (supported) Assert.Equal(MatrixAggregateKind.Sum, matrix!.AggregateKind);
        else Assert.Null(matrix);
        stream.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>将自建矩阵包入报表。保存后绑定同一门店的不同年份以及另一门店的数据，使用正式求值器计算。</summary>
    /// <param name="matrix">原生矩阵片段。</param>
    /// <param name="format">保存格式对应的扩展名。</param>
    /// <returns>预览及打印共用的表格布局。</returns>
    private static async Task<TableLayoutContent> ReopenAndPrepareAsync(string matrix, string format)
    {
        var serializer = new FrxReportTemplateSerializer();
        var service = new ReportTemplateService([serializer, new XmlReportTemplateSerializer(), new JsonReportTemplateSerializer()]);
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(
            $"<Report><ReportPage Name='Page1'><ReportTitleBand Name='Header' Height='260'>{matrix}</ReportTitleBand></ReportPage></Report>"));
        var report = await serializer.ReadAsync(source, new());
        using var saved = new MemoryStream();
        await service.SaveAsync(saved, "matrix." + format, report);
        saved.Position = 0;
        var reopened = await service.LoadAsync(saved, "matrix." + format);
        ReportExecutionContext context = new();
        context.SetTable(new("Sales", new[] { ("A", 2024, 2, 14), ("A", 2025, 1, 10), ("B", 2025, 3, 6) }
            .Select(row => new ReportDataRow(new Dictionary<string, object?>
            {
                ["Shop"] = row.Item1, ["Year"] = row.Item2, ["Month"] = row.Item3, ["Qty"] = row.Item3, ["Amount"] = row.Item4,
            }))));
        var evaluator = new BasicReportExpressionEvaluator();
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }),
        });
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        return Assert.IsType<TableLayoutContent>(component.Content);
    }
}

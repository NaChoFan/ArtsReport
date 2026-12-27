using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>自编原生准备表格夹具，不重新求表达式/分页，也不冒充商业程序集生成的FPX。</summary>
public sealed class FpxTableTests
{
    /// <summary>动态结果表使用完整物理网格，覆盖格不重复显示；准备正文和跨表头合并不再次处理。</summary>
    [Theory]
    [InlineData("TableObject")]
    [InlineData("TableResult")]
    public async Task NativePhysicalTableRestoresFrozenCells(string type)
    {
        using var input = Input($"""
            <preparedreport><pages><ReportPage><DataBand Top="7.56"><{type} Name="Detail" Left="3.78" FixedRows="1" RepeatHeaders="true">
            <TableColumn Width="37.8"/><TableColumn Width="75.6"/>
            <TableRow Height="37.8"><TableCell Text="[Items.Name]" RowSpan="2"/><TableCell Text="37.50" DataColumn="NeverQuery"/></TableRow>
            <TableRow Height="18.9"><TableCell Text="covered-not-printed"/><TableCell Text="done"/></TableRow>
            </{type}></DataBand></ReportPage></pages></preparedreport>
            """);
        var result = await new FpxPreparedLayoutReader().ReadAsync(input);
        var component = result.Layout.Pages[0].Bands[0].Components[0]; var table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(11, component.Bounds.Left, 8); Assert.Equal(12, component.Bounds.Top, 8); Assert.Equal(30, component.Bounds.Width, 8); Assert.Equal(15, component.Bounds.Height, 8);
        Assert.Equal(new[] { 10d, 20d }, table.ColumnWidths); Assert.Equal(2, table.Rows.Count); Assert.Single(table.Rows[1].Cells);
        Assert.Equal("[Items.Name]", table.Rows[0].Cells[0].Text); Assert.Equal(2, table.Rows[0].Cells[0].RowSpan); Assert.True(table.Rows[0].Cells[0].PreserveText);
        Assert.Equal(1 / 3.78, table.Rows[0].Cells[0].Padding!.Top, 8); Assert.True(table.RepeatHeader); Assert.Equal(1, table.HeaderRowCount);
    }

    /// <summary>已准备表格保存新实例重开，保留可空继承、逐边样式、类型原值，HTML/实际PNG和七格式不丢失。</summary>
    [Fact]
    public async Task PreparedTableRoundTripsWithoutRepreparing()
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"明细准备表\",\"pages\":[{\"name\":\"P\"}]}");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 40, Components =
        [new TableObject { Name = "Detail", Width = 60, Height = 20, FontFamily = "Arial", FontSize = 12, Bold = true, BorderLines = ReportBorderLines.All,
            Columns = [new() { Width = 20 }, new() { Width = 40 }], HeaderRowCount = 0, Rows =
            [ new() { Height = 10, Cells = [new() { Text = "跨行 [literal]", RowSpan = 2 }, new() { Text = "37.50", Padding = new() { Left = 1, Top = 2, Right = 1, Bottom = 2 } }] },
              new() { Height = 10, Cells = [new() { Text = "已审核", Bold = false, BorderSides = new() { Left = new() { Color = "#aa1234", Width = 1.23456789 } } }] } ] } ] });
        await report.PrepareAsync(); var table = (TableLayoutContent)report.PreparedPages!.Pages[0].Bands[0].Components[0].Content!;
        var amount = table.Rows[0].Cells[1]; amount.NumericValue = 37.5; amount.FormatString = "0.00"; amount.PreserveText = false;
        string expected = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content); byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(saved);
        Assert.Equal(expected, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Html)).Content));
        Assert.Equal(png, (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content);
        var actual = Assert.IsType<TableLayoutContent>(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.Null(actual.Rows[0].Cells[0].Bold); Assert.False(actual.Rows[1].Cells[0].Bold); Assert.Null(actual.Rows[0].Cells[0].BorderLines);
        Assert.Equal(37.5, actual.Rows[0].Cells[1].NumericValue); Assert.Equal(1.23456789, actual.Rows[1].Cells[0].BorderSides!.Left!.Width);
        foreach (var format in new[] { RenderFormat.Pdf, RenderFormat.Svg, RenderFormat.Docx, RenderFormat.Csv })
            Assert.NotEmpty((await loaded.RenderPreparedAsync(format)).Content);
        await Assert.ThrowsAsync<ReportRenderingException>(() => loaded.RenderPreparedAsync(RenderFormat.Xlsx));
        XlsxExportOptions options = new() { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay };
        Assert.NotEmpty((await loaded.RenderPreparedAsync(RenderFormat.Xlsx, options, default)).Content);
        await Assert.ThrowsAsync<ReportRenderingException>(() => loaded.RenderPreparedAsync(RenderFormat.Xlsx));
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    /// <summary>不完整/越界合并与未实现外观不能被模板缺省容错吞掉。</summary>
    [Theory]
    [InlineData("<TableRow Height='18.9'/>")]
    [InlineData("<TableRow Height='NaN'><TableCell/></TableRow>")]
    [InlineData("<TableRow Visible='false'><TableCell/></TableRow>")]
    [InlineData("<TableRow><TableCell ColSpan='0'/></TableRow>")]
    [InlineData("<TableRow><TableCell ColSpan='2'/></TableRow>")]
    [InlineData("<TableRow><TableCell RowSpan='2'/></TableRow>")]
    [InlineData("<TableRow><TableCell RowSpan='1.5'/></TableRow>")]
    [InlineData("<TableRow><TableCell Visible='false'/></TableRow>")]
    [InlineData("<TableRow><TableCell Angle='90'/></TableRow>")]
    [InlineData("<TableRow><TableCell LineHeight='15'/></TableRow>")]
    [InlineData("<TableRow><TableCell Font='Arial, NaNpt'/></TableRow>")]
    [InlineData("<TableRow><TableCell Border.LeftLine.Width='-1'/></TableRow>")]
    [InlineData("<TableRow><TableCell Border.Style='Unknown'/></TableRow>")]
    [InlineData("<TableRow><TableCell Border.Style='Dash'/></TableRow>")]
    [InlineData("<TableRow><TableCell ArtsReport.CellBoldNull='maybe'/></TableRow>")]
    [InlineData("<TableRow><TableCell><PictureObject/></TableCell></TableRow>")]
    [InlineData("<TableRow><TextObject Text='not a cell'/></TableRow>")]
    public async Task RejectsInvalidFinalTableGrid(string row)
    {
        using Report report = new(); using var good = Input("<preparedreport><pages/></preparedreport>"); await report.LoadPreparedAsync(good); var old = report.PreparedPages;
        using var input = Input("<preparedreport><pages><ReportPage><DataBand><TableResult Name='BadGrid'><TableColumn Width='37.8'/>" + row + "</TableResult></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(input)); Assert.Same(old, report.PreparedPages); Assert.NotNull(error.Data["FpxObjectName"]);
    }

    /// <summary>源行/格别名不复制未打印的原型孩子；最终空字串覆盖原文，源表达式不再执行。</summary>
    [Fact]
    public async Task AliasRowsAndCellsRestoreRuntimeChildrenOnly()
    {
        using var input = Input("""
            <preparedreport><pages><p><b><t><c/><r><x Text=""/></r></t></b></p></pages>
            <sourcepages><ReportPage Name="P"><DataBand Name="B"><TableObject Name="T"><TableColumn Name="Col" Width="37.8"/>
            <TableRow Name="Row" Height="18.9"><TableCell Name="Cell" Text="[Items.Secret]"/><TableCell Name="Unprinted"/></TableRow></TableObject></DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.B"/><t name="Page0.T"/><c name="Page0.Col"/><r name="Page0.Row"/><x name="Page0.Cell"/></dictionary></preparedreport>
            """);
        var restored = await new FpxPreparedLayoutReader().ReadAsync(input);
        var table = Assert.IsType<TableLayoutContent>(restored.Layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal("", Assert.Single(Assert.Single(table.Rows).Cells).Text);
    }

    /// <summary>省略原生列宽/行高使用真实构造器缺省，明确零宽保持零，不生成虚假均分列。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("Width='0'")]
    public async Task NativeAxisDefaultsAndExplicitZeroAreDistinct(string width)
    {
        using var input = Input("<preparedreport><pages><ReportPage><DataBand><TableResult><TableColumn " + width + "/><TableRow><TableCell/></TableRow></TableResult></DataBand></ReportPage></pages></preparedreport>");
        var result = await new FpxPreparedLayoutReader().ReadAsync(input); var component = result.Layout.Pages[0].Bands[0].Components[0];
        var table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(width.Length == 0 ? 17.5 : 0, table.ColumnWidths[0], 8); Assert.Equal(5, table.Rows[0].Height, 8);
        Assert.Equal(width.Length == 0 ? 17.5 : 0, table.ResolveColumnWidths(component.Bounds.Width)[0], 8);
    }

    /// <summary>先按乘积/跨度检查虚拟网格，不为少量行列声明或巨大跨度分配笛卡尔积。</summary>
    [Fact]
    public async Task BoundsVirtualGridBeforeAllocationAndOutput()
    {
        using var input = Input("<preparedreport><pages><ReportPage><DataBand><TableResult>" + string.Concat(Enumerable.Repeat("<TableColumn/>", 1001)) + string.Concat(Enumerable.Repeat("<TableRow/>", 101)) + "</TableResult></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input)); Assert.Contains("超过限额", error.Message);
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components = [new() { ComponentKind = nameof(TableObject),
            Content = new TableLayoutContent { Rows = [new() { Cells = [new() { ColumnSpan = int.MaxValue, RowSpan = int.MaxValue }] }] } }] }] }] };
        using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(output, layout, "bounded")); Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>正式文件/流出口显式选择Excel留白策略，默认仍拒绝且不改原文件/宿主流；选项不泄漏到下一次调用。</summary>
    [Fact]
    public async Task ExportOptionsArePerCallAndPreserveFailureTargets()
    {
        using Report report = new(); using var input = Input("<preparedreport><pages><ReportPage><DataBand><TableResult><TableColumn Width='75.6'/><TableRow Height='37.8'><TableCell Text='001' Padding='3.78,3.78,3.78,3.78'/></TableRow></TableResult></DataBand></ReportPage></pages></preparedreport>");
        await report.LoadPreparedAsync(input); var old = report.PreparedPages; XlsxExportOptions options = new() { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay, AllowFormulas = true };
        using MemoryStream stream = new(); stream.WriteByte(42);
        await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Xlsx, stream)); Assert.Equal(1, stream.Length);
        await report.ExportAsync(RenderFormat.Xlsx, stream, options, default); Assert.True(stream.CanWrite); Assert.Equal(42, stream.ToArray()[0]); Assert.Equal((byte)'P', stream.ToArray()[1]);
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-prepared-options-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old"); await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Xlsx, path)); Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
            await report.ExportAsync(RenderFormat.Xlsx, path, options, default); Assert.True((await File.ReadAllBytesAsync(path)).AsSpan().StartsWith("PK"u8));
            using CancellationTokenSource canceled = new(); canceled.Cancel(); using MemoryStream untouched = new(); untouched.WriteByte(42);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.ExportAsync(RenderFormat.Xlsx, untouched, options, canceled.Token)); Assert.Equal(1, untouched.Length);
            Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Html, default)).Content); Assert.Same(old, report.PreparedPages);
        }
        finally { File.Delete(path); }
    }

    /// <summary>原生表格外框不能被当成权重缩放；矛盾宽高必须明确报错。</summary>
    [Theory]
    [InlineData("Width='75.6'")]
    [InlineData("Height='75.6'")]
    public async Task RejectsContradictoryNativeTableBounds(string bounds)
    {
        using var input = Input("<preparedreport><pages><ReportPage><DataBand><TableResult " + bounds + "><TableColumn Width='37.8'/><TableRow Height='18.9'><TableCell/></TableRow></TableResult></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input)); Assert.Contains("尺寸矛盾", error.Message);
    }

    /// <summary>交叉表的最终结果同样使用表格快照，保存不重新聚合，组件类型和原值/外观继续保留。</summary>
    [Fact]
    public async Task MatrixFinalGridReopensWithoutAggregation()
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"聚合快照\",\"dataSources\":[{\"name\":\"Items\",\"kind\":\"Object\"}],\"pages\":[{\"name\":\"P\"}]}");
        report.RegisterJsonData("Items", "[{\"Region\":\"A\",\"Year\":2026,\"Amount\":2.5},{\"Region\":\"A\",\"Year\":2026,\"Amount\":4.5}]");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 60, Components = [new MatrixObject
        { Name = "Pivot", Width = 80, Height = 20, DataSourceName = "Items", RowExpression = "[Fields.Region]", ColumnExpression = "[Fields.Year]", ValueExpression = "[Fields.Amount]", ExcelNumberFormat = "0.00" }] });
        await report.PrepareAsync(); string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        report.RegisterJsonData("Items", "invalid JSON: 不得重新聚合");
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0; using Report loaded = new(); await loaded.LoadPreparedAsync(saved);
        Assert.Equal(nameof(MatrixObject), loaded.PreparedPages!.Pages[0].Bands[0].Components[0].ComponentKind);
        Assert.Equal(html, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Html)).Content)); Assert.Equal(png, (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content);
        Assert.Contains(Assert.IsType<TableLayoutContent>(loaded.PreparedPages.Pages[0].Bands[0].Components[0].Content).Rows.SelectMany(row => row.Cells), cell => cell.NumericValue == 7);
    }
}

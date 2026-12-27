using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.Xml.Linq;
using System.IO.Compression;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Matrices;

/// <summary>原生末尾总计标题ColSpan及实际数值坐标、三模板和横向分页回归。</summary>
public sealed class MatrixTotalHeaderSpanTests
{
    /// <summary>原生总计首标题与空白占位可严格导入，三模板后聚合数值仍位于标题之后。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeTotalTitleRoundTripAndExcel(TemplateFormat format)
    {
        using var input = Input(Source()); ReportLoadOptions load = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, load); Assert.Empty(load.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var layout = await Layout(report);
        var table = Table(layout.Pages[0]); var total = table.Rows[^1];
        Assert.Equal("Total", total.Cells[0].Text); Assert.Equal(2, total.Cells[0].ColumnSpan); Assert.Equal(1, total.Cells[0].RowSpan);
        Assert.Equal(3, total.Cells.Count); Assert.Equal(new double?[] { 3, 7 }, total.Cells.Skip(1).Select(cell => cell.NumericValue));
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using ZipArchive zip = new(new MemoryStream(xlsx.Content)); using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var sheet = XDocument.Load(sheetStream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var title = Assert.Single(sheet.Descendants(ns + "c").Where(cell => cell.Element(ns + "is")?.Value == "Total"));
        string row = new(((string)title.Attribute("r")!).SkipWhile(char.IsLetter).ToArray());
        // 物理左边距对应空A列，不能再依赖历史漏平移时的绝对列号。
        Assert.Contains(sheet.Descendants(ns + "mergeCell"), cell => (string?)cell.Attribute("ref") == "B" + row + ":C" + row);
        Assert.Equal("3", sheet.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == "D" + row).Element(ns + "v")?.Value);
        Assert.Equal("7", sheet.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == "E" + row).Element(ns + "v")?.Value);
    }

    /// <summary>两片都重复合并标题，跨片数值不丢不重复；关闭总计不生成额外合并行。</summary>
    [Fact]
    public async Task HorizontalPanelsKeepTotalLabelAndNumbers()
    {
        using var input = Input(Source()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]); matrix.HorizontalPagination = true;
        report.Pages[0].Settings.Width = 65;
        var layout = await Layout(report); Assert.Equal(2, layout.Pages.Count);
        Assert.All(layout.Pages, page => { var total = Table(page).Rows[^1]; Assert.Equal(2, total.Cells[0].ColumnSpan); Assert.Equal("Total", total.Cells[0].Text); Assert.Equal(2, total.Cells.Count); });
        Assert.Equal(new double?[] { 3, 7 }, layout.Pages.SelectMany(page => Table(page).Rows[^1].Cells.Skip(1)).Select(cell => cell.NumericValue));
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        matrix.ShowColumnTotals = false; matrix.HorizontalPagination = false;
        Assert.DoesNotContain((await Layout(report)).Pages.SelectMany(page => Table(page).Rows).SelectMany(row => row.Cells), cell => cell.Text == "Total");
    }

    /// <summary>未知跨度、覆盖非空文字或另一个锚点不等价，仍严格拒绝；不能吞数据以撤除诊断。</summary>
    [Theory]
    [InlineData("3", "", "1", "1")]
    [InlineData("2", "不能丢", "1", "1")]
    [InlineData("2", "", "2", "1")]
    [InlineData("2", "", "1", "2")]
    public async Task InvalidNativeSpanStillFailsStrictly(string span, string covered, string coveredSpan, string rowSpan)
    {
        var xml = XDocument.Parse(Source()); var total = xml.Descendants("TableRow").Last();
        total.Elements("TableCell").First().SetAttributeValue("ColSpan", span);
        var cell = total.Elements("TableCell").ElementAt(1); cell.SetAttributeValue("Text", covered); cell.SetAttributeValue("ColSpan", coveredSpan); cell.SetAttributeValue("RowSpan", rowSpan);
        using var input = Input(xml.ToString());
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>JSON等内部模型也不得合并覆盖非空原型；失败不改原始模板或吞聚合值。</summary>
    [Fact]
    public async Task InvalidRoleModelCannotSilentlyDiscardHeader()
    {
        using var input = Input(Source()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]); matrix.Appearance!.Total!.RowHeaders[1].Text = "保留";
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
        Assert.Contains("空白占位", error.Message); Assert.Equal("保留", matrix.Appearance.Total.RowHeaders[1].Text);
    }

    private static TableLayoutContent Table(ReportLayoutPage page) => Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components)).Content);
    private static MemoryStream Input(string source) => new(Encoding.UTF8.GetBytes(source));
    private static async Task<ReportLayoutDocument> Layout(ReportDocument report)
    {
        ReportExecutionContext context = new(); context.SetTable(new("Rows", new[] { ("x", "A", 1), ("y", "A", 2), ("x", "B", 3), ("y", "B", 4) }.Select(item => new ReportDataRow(new Dictionary<string, object?> { ["R"] = "parent", ["L"] = item.Item1, ["C"] = item.Item2, ["V"] = item.Item3 }))));
        BasicReportExpressionEvaluator evaluator = new(); return await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
    private static string Source() => """
        <Report><ReportPage Name="P"><ReportTitleBand Name="D" Height="90.72">
          <MatrixObject Name="M" Width="226.8" Height="90.72" DataSource="Rows" AutoSize="false" ArtsReport.ExcelNumberFormat="0">
            <MatrixRows><Header Expression="[Rows.R]"/><Header Expression="[Rows.L]" Totals="false"/></MatrixRows>
            <MatrixColumns><Header Expression="[Rows.C]" Totals="false"/></MatrixColumns>
            <MatrixCells><Cell Expression="[Rows.V]"/></MatrixCells>
            <TableColumn Width="37.8"/><TableColumn Width="37.8"/><TableColumn Width="56.7"/>
            <TableRow Height="30.24"><TableCell Text="R"/><TableCell Text="L"/><TableCell Text="[C]" AllowExpressions="false"/></TableRow>
            <TableRow Height="30.24"><TableCell Text="[R]" AllowExpressions="false"/><TableCell Text="[L]" AllowExpressions="false"/><TableCell Text="[V]" AllowExpressions="false"/></TableRow>
            <TableRow Height="30.24"><TableCell Text="Total" ColSpan="2"/><TableCell/><TableCell/></TableRow>
          </MatrixObject>
        </ReportTitleBand></ReportPage></Report>
        """;
}

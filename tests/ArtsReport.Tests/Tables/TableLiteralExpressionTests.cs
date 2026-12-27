using ArtsReport.Tests.Export.Excel;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Tables;

/// <summary>单元格禁止表达式时的字面量路径、三格式保存、求值次数与XLSX文本边界。</summary>
public sealed class TableLiteralExpressionTests
{
    /// <summary>原生禁止开关必须保留纯/混合字段原文，启用格仍规范化并只求值一次。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeLiteralPathsSurviveAllFormats(TemplateFormat format)
    {
        const string source = """
        <Report><ReportPage Name="P"><ReportTitleBand Name="B" Height="30.24">
        <TableObject Name="T" Width="151.2" Height="30.24"><TableRow Height="30.24">
        <TableCell Text="[Rows.Name]" AllowExpressions="false"/><TableCell Text="prefix [Rows.Name]" AllowExpressions="false"/>
        <TableCell Text="=1+1" AllowExpressions="false"/><TableCell Text="[Rows.Name]"/>
        </TableRow></TableObject></ReportTitleBand></ReportPage></Report>
        """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var cells = ModelTable(report).Rows[0].Cells;
        Assert.All(cells.Take(3), cell => { Assert.False(cell.AllowExpressions); Assert.Null(cell.Expression); });
        Assert.Equal("[Rows.Name]", cells[0].Text); Assert.Equal("prefix [Rows.Name]", cells[1].Text);
        Assert.True(cells[3].AllowExpressions); Assert.Equal("[Fields.Name]", cells[3].Expression);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        cells = ModelTable(report).Rows[0].Cells; Assert.All(cells.Take(3), cell => Assert.False(cell.AllowExpressions));
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { calls++; return "Ada"; } });
        Assert.Equal(1, calls);
        var result = LayoutTable(layout).Rows[0].Cells;
        Assert.Equal(new[] { "[Rows.Name]", "prefix [Rows.Name]", "=1+1", "Ada" }, result.Select(cell => cell.Text));
        Assert.All(result.Take(3), cell => { Assert.True(cell.PreserveText); Assert.Null(cell.NumericValue); });
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); AssertTextWorkbook(output.Content, 4);
    }

    /// <summary>显式Expression关闭后也只作为原文；启用时保留原有纯数值行为。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DisabledExplicitExpressionDoesNotCallEvaluator(bool enabled)
    {
        var report = Source(new() { Expression = "[Fields.Price]", Text = "fallback", AllowExpressions = enabled, FormatString = "0", NumberFormat = new() { UseLocale = false, DecimalDigits = 0 } });
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { calls++; return 42; } });
        var cell = Assert.Single(LayoutTable(layout).Rows[0].Cells);
        Assert.Equal(enabled ? 1 : 0, calls); Assert.Equal(enabled ? "42" : "[Fields.Price]", cell.Text);
        Assert.Equal(enabled ? 42d : (double?)null, cell.NumericValue); Assert.Equal(!enabled, cell.PreserveText);
    }

    /// <summary>禁止计算的数字形文本及等号文本不能被Excel重新猜成数字或公式。</summary>
    [Theory]
    [InlineData("001")] [InlineData("-1")] [InlineData("=SUM(A1:A3)")]
    public async Task LiteralNumbersAndFormulaTextStayText(string text)
    {
        var report = Source(new() { Text = text, AllowExpressions = false, FormatString = "0" });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => throw new InvalidOperationException("字面量不得求值") });
        Assert.Equal(text, Assert.Single(LayoutTable(layout).Rows[0].Cells).Text);
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); AssertTextWorkbook(output.Content, 1);
    }

    /// <summary>设计器开关复用单格事务，撤销/重做经模型快照仍保存禁止状态。</summary>
    [Fact]
    public async Task DesignerToggleKeepsUndoAndRedoState()
    {
        DesignerState state = new(); state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent); var cell = table.Rows[0].Cells[0];
        state.UpdateTableCell(table, cell, item => item.AllowExpressions = false); Assert.False(cell.AllowExpressions);
        await state.UndoAsync(); Assert.True(Assert.IsType<TableObject>(state.SelectedComponent).Rows[0].Cells[0].AllowExpressions);
        await state.RedoAsync(); Assert.False(Assert.IsType<TableObject>(state.SelectedComponent).Rows[0].Cells[0].AllowExpressions);
    }

    private static TableObject ModelTable(ReportDocument report) => Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
    private static TableLayoutContent LayoutTable(ReportLayoutDocument layout) => Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components)).Content);
    private static ReportDocument Source(TableCell cell) => new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 8, Components = [new TableObject { Name = "T", Width = 40, Height = 8, Rows = [new() { Height = 8, Cells = [cell] }] }] }] }] };
    private static void AssertTextWorkbook(byte[] content, int count)
    {
        XlsxSchemaValidationTests.AssertValid(content);
        using ZipArchive zip = new(new MemoryStream(content)); using var stream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = XDocument.Load(stream); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = xml.Descendants(ns + "c").ToArray(); Assert.Equal(count, cells.Length);
        Assert.All(cells, cell => Assert.Equal("inlineStr", (string?)cell.Attribute("t")));
        Assert.Empty(xml.Descendants(ns + "v")); Assert.Empty(xml.Descendants(ns + "f"));
    }
}

using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Excel;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Server;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>原生缺省留白与产品旧留白意图区分，三格式和宿主选项不互相污染。</summary>
public sealed class FrxDefaultCellPaddingTests
{
    private const string Source = "<Report><ReportPage><ReportTitleBand Height='30.24'><TableObject Width='151.2' Height='30.24'><TableRow Height='30.24'><TableCell Text='native'/><TableCell Text='legacy' ArtsReport.LegacyPadding='true'/><TableCell Text='zero' Padding='0,0,0,0' ArtsReport.LegacyPadding='true'/><TableCell Text='other'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";

    /// <summary>恢复只影响真正省略的原生格；产品标记与显式零优先，保存后重开策略不反转意图。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json, false)] [InlineData(TemplateFormat.Xml, false)] [InlineData(TemplateFormat.Frx, false)]
    [InlineData(TemplateFormat.Json, true)] [InlineData(TemplateFormat.Xml, true)] [InlineData(TemplateFormat.Frx, true)]
    public async Task DefaultsAndLegacyIntentsRoundTrip(TemplateFormat format, bool restore)
    {
        var report = await Read(Source, restore); var cells = Table(report).Rows[0].Cells;
        if (restore) { AssertNative(cells[0].Padding); AssertNative(cells[3].Padding); Assert.NotSame(cells[0].Padding, cells[3].Padding); }
        else Assert.Null(cells[0].Padding);
        Assert.Null(cells[1].Padding); Assert.Equal(0, cells[2].Padding!.Left + cells[2].Padding!.Right);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        if (format == TemplateFormat.Frx)
        {
            var xml = XDocument.Load(saved); var serialized = xml.Descendants("TableCell").ToArray();
            Assert.Equal("true", (string?)serialized[1].Attribute("ArtsReport.LegacyPadding"));
            Assert.Null(serialized[2].Attribute("ArtsReport.LegacyPadding")); saved.Position = 0;
        }
        report = await serializer.ReadAsync(saved, new() { RestoreNativeCellPadding = !restore, RejectUnsupportedContent = true });
        cells = Table(report).Rows[0].Cells;
        if (restore) AssertNative(cells[0].Padding); else Assert.Null(cells[0].Padding);
        Assert.Null(cells[1].Padding); Assert.NotNull(cells[2].Padding); Assert.Equal(0, cells[2].Padding!.Top);
    }

    /// <summary>原生Matrix角色和角区均恢复独立留白，自动尺寸/原聚合/实际XLSX快照输出共用这些值。</summary>
    [Fact]
    public async Task NativeMatrixDefaultsReachLayoutAndXlsx()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-corner.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RestoreNativeCellPadding = true, RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]); matrix.AutoSize = true;
        report.Pages[0].Settings.Width = 300; report.Pages[0].Settings.Height = 300;
        AssertNative(matrix.Appearance!.Headers[0].RowHeaders[0].Padding); AssertNative(matrix.Appearance.Detail.Detail.Padding);
        ReportExecutionContext context = new(); List<ReportDataRow> rows = []; int value = 0;
        foreach (string row in new[] { "one", "two" }) foreach (string column in new[] { "x", "y" })
            rows.Add(new(new Dictionary<string, object?> { ["P"] = "p", ["Q"] = row, ["C1"] = "X", ["C2"] = column, ["V"] = ++value }));
        context.SetTable(new("Rows", rows)); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        AssertNative(table.Rows[0].Cells[0].Padding);
        Assert.Equal(new[] { 1d, 2d, 3d, 4d }, table.Rows.SelectMany(row => row.Cells).Where(cell => cell.NumericValue is not null).Select(cell => cell.NumericValue!.Value).Order());
        await Assert.ThrowsAsync<ReportRenderingException>(() => new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }));
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay } });
        XlsxSchemaValidationTests.AssertValid(output.Content);
    }

    /// <summary>设计器旧入口保留旧导入，新入口本次恢复；下一次旧入口不会继承上次策略。</summary>
    [Fact]
    public async Task DesignerImportPolicyIsPerOpen()
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Source, "native.frx"); Assert.Null(Table(state.Report).Rows[0].Cells[0].Padding);
        await state.OpenTemplateAsync(Source, "native.frx", true); Assert.Null(state.ErrorMessage); AssertNative(Table(state.Report).Rows[0].Cells[0].Padding);
        await state.OpenTemplateAsync(Source, "native.frx"); Assert.Null(Table(state.Report).Rows[0].Cells[0].Padding);
    }

    /// <summary>服务端恢复开关只影响当前请求，底层模板加载使用同一选项而非全局状态。</summary>
    [Fact]
    public async Task ServerImportPolicyIsRequestScoped()
    {
        ServerReportRenderService server = new(); ServerReportRenderRequest request = new() { TemplateContent = Source, TemplateFileName = "native.frx", RestoreNativeCellPadding = true };
        string restored = Encoding.UTF8.GetString((await server.RenderHtmlAsync(request)).Content); Assert.Contains("padding:", restored);
        request.RestoreNativeCellPadding = false; string legacy = Encoding.UTF8.GetString((await server.RenderHtmlAsync(request)).Content);
        // 显式零格始终有padding，只核对原生首格的新增毫米留白。
        Assert.Contains("0.264550", restored); Assert.DoesNotContain("0.264550", legacy);
    }

    private static TableObject Table(ReportDocument report) => Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
    private static void AssertNative(ReportPadding? padding)
    {
        Assert.NotNull(padding); Assert.Equal(2 / 3.78, padding.Left, 9); Assert.Equal(1 / 3.78, padding.Top, 9);
        Assert.Equal(2 / 3.78, padding.Right, 9); Assert.Equal(1 / 3.78, padding.Bottom, 9);
    }
    private static async Task<ReportDocument> Read(string xml, bool restore)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RestoreNativeCellPadding = restore, RejectUnsupportedContent = true });
    }
}

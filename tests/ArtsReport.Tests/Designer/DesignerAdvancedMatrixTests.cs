using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Designer;

/// <summary>由空白页与设计命令创建独立高级矩阵，验证排名、折叠、聚合、迷你趋势、受限转换及离线输出。</summary>
public sealed class DesignerAdvancedMatrixTests
{
    private const string Records = """
        [{"Team":"North","Part":"Ink","Desk":"A","Buyer":"Aster","Net":30},
         {"Team":"North","Part":"Pen","Desk":"A","Buyer":"Birch","Net":15},
         {"Team":"South","Part":"Paper","Desk":"B","Buyer":"Cedar","Net":50},
         {"Team":"South","Part":"Paper","Desk":"A","Buyer":"Aster","Net":25}]
        """;
    private const string PreviewData = """{"version":1,"dataSources":{"Sales":""" + Records + "}}";

    /// <summary>第一轴和第二轴共享记录，但营业额不重复累计。排名外的小计和总计分别使用自己的作用域。</summary>
    /// <param name="format">采用的可编辑设计格式。</param>
    /// <returns>验证重开、实际准备、重新展开和 PDF 输出的异步任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("xml")]
    [InlineData("json")]
    public async Task ParallelColumnsRankIndependentlyAndDoNotDoubleCount(string format)
    {
        var (state, matrix) = Blank();
        MatrixAdvancedOptions settings = new()
        {
            PrimaryTitle = "Desk group", SecondaryTitle = "Buyer group", SecondaryExpression = "[Sales.Buyer]",
            TopCount = 1, OtherTitle = "Remainder", ShowItemCount = true, NumberChildren = true,
            AllowColumnCollapse = true, AllowRowCollapse = true, AllowSort = true, CollapseChildren = true,
        };
        Assert.True(state.ApplyAdvancedMatrix(matrix, settings, true), state.ErrorMessage);
        string file = "rank." + format;
        string saved = await state.SaveTemplateAsync(file);
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("Aster", saved);
        var reopened = new DesignerState();
        await reopened.OpenTemplateWithPreviewDataAsync(saved, file, PreviewData);
        Assert.Null(reopened.ErrorMessage);
        Assert.Empty(reopened.ImportDiagnostics);
        string html = WebUtility.HtmlDecode(await reopened.PreviewHtmlAsync());
        Assert.Null(reopened.ErrorMessage);
        Assert.Contains("North (2)", html);
        Assert.DoesNotContain("1. Ink", html);
        Assert.Contains("Aster", html);
        Assert.DoesNotContain("Cedar", html);
        Assert.Contains("Remainder (2)", html);
        var toggle = Regex.Match(html, """data-arts-table-command="([a-f0-9]+)"[^>]*>(?:(?!</td>).)*North \(2\)""", RegexOptions.Singleline);
        Assert.True(toggle.Success, html);
        await reopened.HandleTableCommandAsync(toggle.Groups[1].Value);
        string expanded = WebUtility.HtmlDecode(reopened.PreviewHtml!);
        Assert.Contains("1. Ink", expanded);
        Assert.Contains("2. Pen", expanded);
        await reopened.HandleTableCommandAsync(toggle.Groups[1].Value);
        Assert.Equal(expanded, WebUtility.HtmlDecode(reopened.PreviewHtml!));
        // A、B 两个主分组在 North 上只有 A 有值。按 B 降序仍须保留缺值的 North，并保持已展开状态。
        var sort = Regex.Match(expanded, """data-arts-table-command="([a-f0-9]+)"[^>]*>(?:(?!</td>).)*?>?B<""", RegexOptions.Singleline);
        Assert.True(sort.Success, expanded);
        await reopened.HandleTableCommandAsync(sort.Groups[1].Value);
        Assert.Null(reopened.ErrorMessage);
        string sorted = WebUtility.HtmlDecode(reopened.PreviewHtml!);
        Assert.Contains("South (1)", sorted);
        Assert.Contains("1. Ink", sorted);
        Assert.True(sorted.IndexOf("South (1)", StringComparison.Ordinal) < sorted.IndexOf("North (2)", StringComparison.Ordinal));
        Assert.False(reopened.HasUnsavedChanges);

        using var report = new Report();
        await report.LoadContentAsync(saved, file);
        report.RegisterJsonData("Sales", Records);
        var layout = await report.PrepareAsync();
        var table = Grid(layout);
        Assert.Equal(2, table.HeaderRowCount);
        Assert.Equal(5, table.Rows.Count);
        Assert.Equal(new[] { "70", "50", "55", "65", "120" }, table.Rows[^1].Cells.Skip(1).Select(cell => cell.Text));
        Assert.True((await report.RenderPreparedAsync(RenderFormat.Pdf)).Content.AsSpan().StartsWith("%PDF-"u8));
    }

    /// <summary>验证百分比使用实际列合计作分母，折线按原始记录顺序绘制，撤销后回到无高级配置的设计。</summary>
    /// <returns>准备报表、核对矢量对象和撤销的异步任务。</returns>
    [Fact]
    public async Task TrendAndGaugeUseOriginalRecordsAndColumnTotals()
    {
        var (state, matrix) = Blank();
        Assert.True(state.ApplyAdvancedMatrix(matrix, new() { ShowProgress = true, ShowTrend = true, TrendHeight = 14 }, true), state.ErrorMessage);
        var content = await state.SaveTemplateAsync("trend.frx");
        using var report = new Report();
        await report.LoadContentAsync(content, "trend.frx");
        report.RegisterJsonData("Sales", Records);
        var layout = await report.PrepareAsync();
        var grid = Grid(layout);
        Assert.Equal(14, grid.Rows[^2].Height, 6);
        Assert.Equal(30d / 70, grid.Rows.Single(row => row.Cells[0].Text == "Ink").Cells[1].NumericValue!.Value, 6);
        Assert.Equal("120", grid.Rows[^2].Cells[^1].Text);
        var children = grid.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Components).ToArray();
        Assert.Contains(children, child => child.SourceName == "MatrixProgress" && child.Content is ShapeLayoutContent);
        Assert.Contains(children, child => child.SourceName == "MatrixTrend" && child.Content is LineLayoutContent);
        Assert.True((await report.RenderPreparedAsync(RenderFormat.Pdf)).Content.AsSpan().StartsWith("%PDF-"u8));
        await state.UndoAsync();
        Assert.Null(Assert.IsType<MatrixObject>(state.SelectedComponent).Advanced);
    }

    /// <summary>创建独立的两行矩阵原型，同时验证含函数的原件和可继续设计的转换副本。</summary>
    /// <returns>本次测试独占的源文档。</returns>
    private static XDocument ListSumSource() => XDocument.Parse("""
            <Report>
              <ScriptText><![CDATA[namespace FastReport { public class ReportScript {
                public object AddPrices(List<dynamic> input) { dynamic total = 0;
                    foreach (dynamic price in input) total += price; return total; }
              } }]]></ScriptText>
              <Dictionary><TableDataSource Name="Sales" Enabled="true">
                <Column Name="Team"/><Column Name="Desk"/><Column Name="Net"/>
              </TableDataSource></Dictionary>
              <ReportPage Name="Sheet"><ReportTitleBand Name="Top" Height="70">
                <AdvMatrixObject Name="Prices" DataSource="Sales" Width="250" Height="45">
                  <Rows><Descriptor Expression="[Sales.Team]"/></Rows>
                  <Columns><Descriptor Expression="[Sales.Desk]"/></Columns>
                  <TableColumn Width="100"/><TableColumn Width="150" AutoSize="true"/>
                  <TableRow Height="25"><TableCell Text="Team"/><TableCell Text="[Desk]"/></TableRow>
                  <TableRow Height="20"><TableCell Text="[Team]"/><TableCell Text="[AddPrices([Sales.Net])]"/></TableRow>
                </AdvMatrixObject>
              </ReportTitleBand></ReportPage>
            </Report>
            """);

    /// <summary>带原生编辑基线的阶梯矩阵改变折叠和子项编号后，另存为产品 JSON，再开时可继续维护并用实际数据预览。</summary>
    /// <returns>重开、交互和聚合核对的任务。</returns>
    [Fact]
    public async Task NativeSteppedMatrixEditedAndReopenedAsJsonKeepsGrouping()
    {
        var input = ListSumSource();
        input.Root!.Element("ScriptText")!.Remove();
        input.Root.SetAttributeValue("ReportInfo.Created", "2025-02-01");
        input.Descendants("TableDataSource").Single().Add(new XElement("Column", new XAttribute("Name", "Part")));
        var pivot = input.Descendants("AdvMatrixObject").Single();
        var group = pivot.Element("Rows")!.Element("Descriptor")!;
        group.SetAttributeValue("Stepped", true);
        group.Add(new XElement("Descriptor", new XAttribute("Expression", "[Sales.Part]")));
        var parent = pivot.Elements("TableRow").Last();
        parent.Elements("TableCell").Last().SetAttributeValue("Text", "[Sum([Sales.Net])]");
        var child = new XElement(parent);
        child.Element("TableCell")!.SetAttributeValue("Text", "[Part]");
        pivot.Add(child);
        pivot.SetAttributeValue("Height", 65);
        var editor = new DesignerState();
        await editor.OpenTemplateAsync(input.ToString(), "native.frx");
        Assert.Null(editor.ErrorMessage);
        Assert.Empty(editor.ImportDiagnostics);
        Assert.True(editor.HasNativeAdvancedMatrix);
        var band = editor.Report.Pages[0].Bands.Single();
        var item = Assert.IsType<MatrixObject>(Assert.Single(band.Components));
        editor.SelectBand(band);
        editor.SelectComponent(item);
        Assert.True(item.SteppedRows);
        Assert.True(editor.ApplyAdvancedMatrix(item, new()
        {
            AllowRowCollapse = true, CollapseChildren = true, NumberChildren = true, ShowItemCount = true,
        }, true), editor.ErrorMessage);
        string copy = await editor.SaveTemplateAsync("edited.artsreport.json");
        Assert.Null(editor.ErrorMessage);
        var opened = new DesignerState();
        await opened.OpenTemplateWithPreviewDataAsync(copy, "edited.artsreport.json", PreviewData);
        Assert.Null(opened.ErrorMessage);
        Assert.False(opened.HasNativeAdvancedMatrix);
        var html = WebUtility.HtmlDecode(await opened.PreviewHtmlAsync());
        Assert.Null(opened.ErrorMessage);
        Assert.Contains("North (2)", html);
        Assert.Contains("South (1)", html);
        Assert.Contains(">45<", html);
        Assert.DoesNotContain("1. Ink", html);
        var toggle = Regex.Match(html, """data-arts-table-command="([a-f0-9]+)"[^>]*>(?:(?!</td>).)*North \(2\)""", RegexOptions.Singleline);
        Assert.True(toggle.Success);
        await opened.HandleTableCommandAsync(toggle.Groups[1].Value);
        Assert.Contains("1. Ink", WebUtility.HtmlDecode(opened.PreviewHtml!));
        Assert.False(opened.HasUnsavedChanges);
    }

    /// <summary>打开原件时保留诊断和严格拒绝。用户明示转换后保留编辑、支持另存和撤销，脚本被改动后拒绝清理。</summary>
    /// <returns>真实设计器命令、严格业务重开和两次历史恢复的异步验证。</returns>
    [Fact]
    public async Task DesignerConversionCreatesEditableCopyOnlyAfterExplicitAction()
    {
        string original = ListSumSource().ToString();
        var editor = new DesignerState();
        await editor.OpenTemplateAsync(original, "source.frx");
        Assert.Null(editor.ErrorMessage);
        Assert.True(editor.HasAdvancedSumConversion);
        Assert.Equal("FRX_ADVMATRIX_STATIC_SUM", Assert.Single(editor.ImportDiagnostics).Code);
        var source = await editor.SaveTemplateAsync("source.frx");
        Assert.Contains("AddPrices", source);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(source));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(
            stream, new ReportLoadOptions { RejectUnsupportedContent = true }));
        editor.UpdateReportName("销售额复核");
        Assert.True(await editor.ConvertAdvancedSumAsync(), editor.ErrorMessage);
        Assert.False(editor.HasAdvancedSumConversion);
        Assert.Empty(editor.ImportDiagnostics);
        Assert.True(editor.HasUnsavedChanges);
        Assert.Empty(editor.Report.ScriptCode);
        Assert.Equal("销售额复核", editor.Report.Name);
        var file = await editor.SaveTemplateAsync("copy.frx");
        Assert.DoesNotContain("AddPrices", file);
        Assert.DoesNotContain("ScriptText", file);
        using var report = new Report();
        await report.LoadContentAsync(file, "copy.frx", new ReportLoadOptions { RejectUnsupportedContent = true });
        report.RegisterJsonData("Sales", Records);
        Assert.Contains(Grid(await report.PrepareAsync()).Rows.SelectMany(row => row.Cells), cell => cell.Text == "45");
        await editor.UndoAsync();
        Assert.True(editor.HasAdvancedSumConversion);
        Assert.Contains("AddPrices", await editor.SaveTemplateAsync("restored.frx"));
        await editor.RedoAsync();
        Assert.False(editor.HasAdvancedSumConversion);
        Assert.Empty(editor.Report.ScriptCode);
        await editor.UndoAsync();
        editor.Report.ScriptCode = editor.Report.ScriptCode.Replace("total = 0", "total = 1");
        editor.MarkChanged();
        Assert.False(await editor.ConvertAdvancedSumAsync());
        Assert.True(editor.HasAdvancedSumConversion);
        Assert.Contains("total = 1", editor.Report.ScriptCode);
        Assert.NotNull(editor.ErrorMessage);
    }

    /// <summary>显式求和转换不会修改原始来源，只在完整函数体和全部调用都可证明时成功。</summary>
    /// <returns>核对转换副本通过严格导入并真实汇总的任务。</returns>
    [Fact]
    public async Task ListSumConversionRequiresPureMethodAndKnownCalls()
    {
        var input = ListSumSource();
        Assert.True(FrxReportTemplateSerializer.TryConvertAdvancedListSum(input, out var copy));
        Assert.NotNull(input.Root!.Element("ScriptText"));
        Assert.Null(copy!.Root!.Element("ScriptText"));
        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(copy.ToString()));
        await new FrxReportTemplateSerializer().ReadAsync(stream, new ReportLoadOptions { RejectUnsupportedContent = true });
        using var report = new Report();
        await report.LoadContentAsync(copy.ToString(), "sum.frx");
        report.RegisterJsonData("Sales", Records);
        var grid = Grid(await report.PrepareAsync());
        Assert.Contains(grid.Rows.SelectMany(row => row.Cells), cell => cell.Text == "45");
        string original = input.ToString();
        foreach (var invalid in new[]
        {
            original.Replace("total = 0", "total = 1"),
            original.Replace("return total;", "Other(); return total;"),
            original.Replace("total += price", "total += total"),
            original.Replace("Sales.Net", "Other.Net"),
            original.Replace("Sales.Net", "Sales.Missing"),
            original.Replace("Sales.Net", "Sales.Net + 1"),
            original.Replace("[Desk]", "[AddPrices([Sales.Net])]"),
            original.Replace("AddPrices([Sales.Net])", "AddPrices([Sales.Net]) + 1"),
            original.Replace("<Report>", """<Report StartReportEvent="Other">"""),
        }) Assert.False(FrxReportTemplateSerializer.TryConvertAdvancedListSum(XDocument.Parse(invalid), out _));
    }

    /// <summary>按空白新建、添加对象源和字段、插入矩阵及选择两个行维度的顺序得到可配置原型。</summary>
    /// <returns>设计器及当前矩阵。</returns>
    private static (DesignerState State, MatrixObject Matrix) Blank()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        state.AddDataSource();
        var sales = Assert.Single(state.Report.DataSources);
        state.UpdateDataSourceName(sales, "Sales");
        state.UpdateDataSourceKind(sales, ReportDataSourceKind.Object);
        foreach (var key in new[] { "Team", "Part", "Desk", "Buyer", "Net" })
        {
            state.AddDataField(sales);
            var field = sales.Fields[^1];
            state.UpdateDataFieldName(sales, field, key);
            state.UpdateDataField(field, item => { item.DisplayName = key; item.DataType = key == "Net" ? "Decimal" : "String"; });
        }
        state.SelectBand(state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data));
        state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        var draft = new DesignerMatrixSetup(sales)
        {
            Row = "[Sales.Team]", ChildRow = "[Sales.Part]", Column = "[Sales.Desk]", Value = "[Sales.Net]",
        };
        Assert.True(draft.Apply(state, matrix));
        return (state, matrix);
    }

    /// <summary>取得实际渲染的唯一网格，排除只检查设计模型的假通过。</summary>
    /// <param name="layout">本次业务准备的输出。</param>
    /// <returns>统一排版层生成的表格对象。</returns>
    private static TableLayoutContent Grid(ReportLayoutDocument layout) =>
        Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => component.Content).OfType<TableLayoutContent>());
}

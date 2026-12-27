using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Rendering;
using ArtsReport.Export.Word;
using ArtsReport.Export.Excel;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.Abstractions;
using System.Xml.Linq;
using System.IO.Compression;

namespace ArtsReport.Tests.Tables;

/// <summary>原生多行固定表头跨页时必须整体重复，正文表达式只求值一次。</summary>
public sealed class TableHeaderRowCountTests
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-multiheader.frx"));

    /// <summary>省略RepeatHeaders应取原生true，2行表头+2行正文24mm恰好每页，正文共执行4次。</summary>
    [Fact]
    public async Task NativeTwoHeadersRepeatWithoutReevaluatingBody()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (expression, _) => { calls++; return expression; } });
        Assert.Equal(2, layout.Pages.Count); Assert.Equal(4, calls);
        foreach (var page in layout.Pages)
        {
            var table = Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components)).Content);
            Assert.Equal(2, table.HeaderRowCount); Assert.Equal(4, table.Rows.Count);
            Assert.Equal("HeaderA", table.Rows[0].Cells[0].Text); Assert.Equal("HeaderB", table.Rows[1].Cells[0].Text);
        }
    }

    /// <summary>三格式保留声明行数而非运行钳制值，重复开关可独立关闭。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task AllFormatsPreserveDeclaredCountAndRepeatFlag(int format)
    {
        var report = await Read(); var table = Table(report); table.HeaderRowCount = 99; table.RepeatHeader = false;
        IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream buffer = new(); await serializer.WriteAsync(report, buffer, new()); buffer.Position = 0;
        var restored = Table(await serializer.ReadAsync(buffer, new()));
        Assert.Equal(99, restored.HeaderRowCount); Assert.False(restored.RepeatHeader); Assert.Equal(5, restored.GetEffectiveHeaderRowCount());
    }

    /// <summary>显式0/过大值与旧null不同，运行钳制保留至少一行正文，源配置不修改。</summary>
    [Theory]
    [InlineData(null, 1)] [InlineData(0, 0)] [InlineData(2, 2)] [InlineData(6, 5)] [InlineData(int.MaxValue, 5)]
    public async Task EffectiveCountHasNativeClampAndLegacyDefault(int? count, int expected)
    {
        var report = await Read(); var table = Table(report); table.HeaderRowCount = count;
        Assert.Equal(expected, table.GetEffectiveHeaderRowCount()); Assert.Equal(count, table.HeaderRowCount);
        table.Rows.Clear(); Assert.Equal(0, table.GetEffectiveHeaderRowCount());
    }

    /// <summary>关闭重复不删除声明，也不在续页复制前两行。</summary>
    [Fact]
    public async Task DisabledRepeatDoesNotDuplicateHeaders()
    {
        var report = await Read(); Table(report).RepeatHeader = false; var layout = await Layout(report);
        var rows = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => (TableLayoutContent)component.Content!).SelectMany(content => content.Rows).ToArray();
        Assert.Equal(6, rows.Length); Assert.Single(rows.Where(row => row.Cells[0].Text == "HeaderA"));
    }

    /// <summary>表头块内部RowSpan整体重复，不在两行表头中间切页。</summary>
    [Fact]
    public async Task InternalHeaderSpanRepeatsIntact()
    {
        var report = await Read(); var table = Table(report); table.Rows[0].Cells[0].RowSpan = 2; table.Rows[1].Cells.Clear();
        var layout = await Layout(report); Assert.Equal(2, layout.Pages.Count);
        foreach (var page in layout.Pages)
        {
            var content = (TableLayoutContent)Assert.Single(page.Bands.SelectMany(band => band.Components)).Content!;
            Assert.Equal(2, content.Rows[0].Cells[0].RowSpan); Assert.Empty(content.Rows[1].Cells);
        }
    }

    /// <summary>跨越重复区边界的RowSpan不能在后页丢一半，必须明确失败。</summary>
    [Fact]
    public async Task HeaderToDetailSpanIsExplicitlyRejected()
    {
        var report = await Read(); Table(report).Rows[1].Cells[0].RowSpan = 2;
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report)); Assert.Contains("RowSpan", error.Message);
    }

    /// <summary>表头+首个明细在全新页也放不下时明确失败，不无限换页或越过页脚。</summary>
    [Fact]
    public async Task OversizedHeaderAndDetailBlockIsNotAllowedToOverflow()
    {
        var report = await Read(); report.Pages[0].Settings.Height = 12;
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report)); Assert.Contains("完整表头", error.Message);
    }

    /// <summary>HTML每个实际分页片段用两行thead；DOCX两行均标记tblHeader并通过包Schema。</summary>
    [Fact]
    public async Task HtmlAndDocxHaveTwoHeaderRowsPerPart()
    {
        var layout = await Layout(await Read()); var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string markup = Encoding.UTF8.GetString(html.Content);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(markup, "<thead>").Count);
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(markup, "<thead>(.*?)</thead>", System.Text.RegularExpressions.RegexOptions.Singleline))
        { Assert.Contains("HeaderA", match.Value); Assert.Contains("HeaderB", match.Value); }
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(docx.Content);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Assert.Equal(4, Entry(docx.Content, "word/document.xml").Descendants(w + "tblHeader").Count());
    }

    /// <summary>XLSX每页片段拥有两行冻结区，不能只冻结第一行；原生正文仍可编辑。</summary>
    [Fact]
    public async Task XlsxFreezesBothHeaderRows()
    {
        var layout = await Layout(await Read()); var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(output.Content); XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (string name in new[] { "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml" })
            Assert.Equal("2", Entry(output.Content, name).Descendants(s + "pane").Single().Attribute("ySplit")!.Value);
    }

    /// <summary>状态修改保留单次撤销、拒绝负数而不写快照，结构变化后仍保留声明值。</summary>
    [Fact]
    public async Task DesignerCountEditHasSingleUndoTransaction()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableHeaders(table, -1, false); Assert.False(state.CanUndo); Assert.Equal(2, table.HeaderRowCount);
        state.UpdateTableHeaders(table, 3, false); Assert.Equal(3, table.HeaderRowCount); Assert.False(table.RepeatHeader);
        await state.UndoAsync(); var old = (TableObject)state.SelectedComponent!; Assert.Equal(2, old.HeaderRowCount); Assert.True(old.RepeatHeader);
        await state.RedoAsync(); Assert.Equal(3, ((TableObject)state.SelectedComponent!).HeaderRowCount);
    }

    /// <summary>坏原生声明不允许小数截断或回退旧默认。</summary>
    [Theory]
    [InlineData("-1")] [InlineData("1.5")] [InlineData("NaN")] [InlineData("99999999999999999")]
    public async Task MalformedNativeCountsAreLocated(string value)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source.Replace("FixedRows=\"2\"", $"FixedRows=\"{value}\"", StringComparison.Ordinal)));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
        Assert.Contains("FRX_TABLE_HEADER_ROWS_INVALID", error.Message); Assert.Contains("Headers", error.Message);
    }

    /// <summary>负数在预览前可定位，直接布局也明确拒绝。</summary>
    [Fact]
    public async Task NegativeCountFailsValidationAndLayout()
    {
        var report = await Read(); Table(report).HeaderRowCount = -1;
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TABLE_HEADER_ROWS_INVALID");
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>页脚占用参与每页容量，两行完整表头不能覆盖页脚；四个明细各自落到四页。</summary>
    [Fact]
    public async Task FooterReservationAppliesToAllRepeatedHeaderParts()
    {
        var report = await Read(); report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageFooter, Height = 5 });
        var layout = await Layout(report); Assert.Equal(4, layout.Pages.Count);
        foreach (var page in layout.Pages)
        {
            var component = Assert.Single(page.Bands.SelectMany(band => band.Components));
            var table = (TableLayoutContent)component.Content!; Assert.Equal(3, table.Rows.Count); Assert.Equal(2, table.HeaderRowCount);
            Assert.True(component.Bounds.Bottom <= 20.000001);
        }
    }

    /// <summary>属性事件支持整数和清空；清空恢复旧单行语义，撤销仍恢复显式声明。</summary>
    [Fact]
    public async Task InspectorCountEventCommitsAndClearsInsideStateTransaction()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        var inspector = new ArtsReport.Designer.WebAssembly.Components.PropertyInspector();
        inspector.GetType().GetProperty("State", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(inspector, state);
        var method = inspector.GetType().GetMethod("UpdateTableHeaderCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        method.Invoke(inspector, [table, new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "3" }]); Assert.Equal(3, table.HeaderRowCount);
        method.Invoke(inspector, [table, new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "" }]); Assert.Null(table.HeaderRowCount); Assert.Equal(1, table.GetEffectiveHeaderRowCount());
        await state.UndoAsync(); Assert.Equal(3, ((TableObject)state.SelectedComponent!).HeaderRowCount);
    }

    /// <summary>历史无FixedRows保持旧产品单行和显式重复开关，新声明0则没有任何表头。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacyAndExplicitZeroStayDistinct(bool explicitZero)
    {
        string xml = explicitZero ? Source.Replace("FixedRows=\"2\"", "FixedRows=\"0\"", StringComparison.Ordinal) : Source.Replace("FixedRows=\"2\"", "RepeatHeaders=\"true\"", StringComparison.Ordinal);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); var table = Table(await new FrxReportTemplateSerializer().ReadAsync(input, new()));
        Assert.True(table.RepeatHeader); Assert.Equal(explicitZero ? 0 : 1, table.GetEffectiveHeaderRowCount());
        Assert.Equal(explicitZero ? 0 : (int?)null, table.HeaderRowCount);
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static async Task<ReportDocument> Read() { using MemoryStream input = new(Encoding.UTF8.GetBytes(Source)); return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }); }
    private static Task<ReportLayoutDocument> Layout(ReportDocument report) => new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => value });
    private static XDocument Entry(byte[] bytes, string name) { using ZipArchive archive = new(new MemoryStream(bytes)); using var stream = archive.GetEntry(name)!.Open(); return XDocument.Load(stream); }
}

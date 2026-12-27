using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Rendering;
using System.Text;
using ArtsReport.Export.Word;
using ArtsReport.Export.Excel;
using System.IO.Compression;

namespace ArtsReport.Tests.Matrices;

/// <summary>原生Matrix模板外观和手工行高实际贯通，不用模板占位文字替代聚合或格式化后的原始数值。</summary>
public sealed class MatrixAppearanceTests
{
    /// <summary>三格式往返后模板外观重复到两数据列和两明细行，独立总计样式/行高保持。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeAppearanceAndHeightsSurviveRoundTrip(TemplateFormat format)
    {
        var report = await Read();
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var result = await Layout(report);
        var table = Table(result);
        Assert.Equal(new[] { 6d, 9, 9, 12 }, table.Rows.Select(row => Math.Round(row.Height, 8)));
        Assert.Equal("Category", table.Rows[0].Cells[0].Text);
        Assert.Equal("Total", table.Rows[^1].Cells[0].Text);
        Assert.Equal("#112233", table.Rows[0].Cells[0].Background);
        Assert.Equal("#223344", table.Rows[0].Cells[1].Background);
        Assert.True(table.Rows[0].Cells[1].Italic);
        Assert.Equal(TextHorizontalAlignment.Right, table.Rows[1].Cells[1].HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Center, table.Rows[1].Cells[1].VerticalAlignment);
        Assert.Equal("#556677", table.Rows[1].Cells[1].Background);
        Assert.Equal("#aa0000", table.Rows[1].Cells[1].Foreground);
        Assert.Equal(14, table.Rows[1].Cells[1].FontSize);
        Assert.Equal(ReportBorderLines.Bottom, table.Rows[1].Cells[1].BorderLines);
        Assert.Equal(2.5, table.Rows[1].Cells[1].BorderWidth);
        Assert.Equal("#667788", table.Rows[1].Cells[^1].Background);
        Assert.Equal("#99aabb", table.Rows[^1].Cells[^1].Background);
        Assert.Equal(10, table.Rows[^1].Cells[^1].NumericValue);
        Assert.DoesNotContain(table.Rows.SelectMany(row => row.Cells), cell => cell.Text.Contains("placeholder") || cell.Text.Contains("replace-numeric"));
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = result })).Content);
        Assert.Contains("#556677", html); Assert.Contains("#aa0000", html); Assert.Contains("2.5px", html);
        var word = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = result });
        DocxExportTests.AssertValid(word.Content);
        using ZipArchive archive = new(new MemoryStream(word.Content), ZipArchiveMode.Read);
        using Stream document = archive.GetEntry("word/document.xml")!.Open();
        using StreamReader reader = new(document);
        string nativeWord = await reader.ReadToEndAsync();
        Assert.Contains("556677", nativeWord, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("aa0000", nativeWord, StringComparison.OrdinalIgnoreCase);
        var excel = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = result });
        XlsxSchemaValidationTests.AssertValid(excel.Content);
    }

    /// <summary>Matrix条件规则在模板基色之后应用，保持粗斜体明确false覆盖及原聚合数值。</summary>
    [Fact]
    public async Task ConditionalStyleOverridesNativeTemplate()
    {
        var report = await Read(); var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrix.CellStyleRules.Add(new() { Name = "threshold", MinimumValue = 1, Background = "#ff0000", Bold = false, Italic = false });
        var cell = Table(await Layout(report)).Rows[1].Cells[1];
        Assert.Equal("#ff0000", cell.Background); Assert.False(cell.Bold); Assert.False(cell.Italic);
        Assert.Equal(1, cell.NumericValue); Assert.Equal("0.00", cell.FormatString);
    }

    /// <summary>两级行列父级小计分别使用对应行/列角色，不把明细样式错套到交叉小计或总计。</summary>
    [Fact]
    public async Task MultiLevelSubtotalAppearanceUsesBothAxisRoles()
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-manual-columns.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrix.ShowSubtotals = true; matrix.ShowColumnTotals = true;
        matrix.Appearance = new() { Headers = [new() { Height = 6 }, new() { Height = 7 }],
            Detail = new() { Height = 9, Detail = new() { Background = "#111111" }, Subtotals = [new() { Background = "#222222" }], Total = new() { Background = "#333333" } },
            Subtotals = [new() { Height = 13, Detail = new() { Background = "#444444" }, Subtotals = [new() { Background = "#555555" }], Total = new() { Background = "#666666" } }],
            Total = new() { Height = 17, Detail = new() { Background = "#777777" }, Subtotals = [new() { Background = "#888888" }], Total = new() { Background = "#999999" } } };
        ReportExecutionContext context = new(); context.SetTable(new("Rows", Enumerable.Range(0, 4).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = index / 2, ["C"] = index / 2, ["L"] = index % 2, ["V"] = 1 }))));
        BasicReportExpressionEvaluator evaluator = new();
        var result = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Table(result);
        Assert.Equal(new[] { 6d, 7, 9, 9, 13, 9, 9, 13, 17 }, table.Rows.Select(row => row.Height));
        Assert.Equal("#111111", table.Rows[2].Cells[2].Background);
        Assert.Equal("#222222", table.Rows[2].Cells[4].Background);
        Assert.Equal("#333333", table.Rows[2].Cells[^1].Background);
        Assert.Equal("#444444", table.Rows[4].Cells[2].Background);
        Assert.Equal("#555555", table.Rows[4].Cells[4].Background);
        Assert.Equal("#666666", table.Rows[4].Cells[^1].Background);
        Assert.Equal("#777777", table.Rows[^1].Cells[2].Background);
        Assert.Equal("#888888", table.Rows[^1].Cells[4].Background);
        Assert.Equal("#999999", table.Rows[^1].Cells[^1].Background);
        Assert.Equal(4, table.Rows[^1].Cells[^1].NumericValue);
    }

    /// <summary>外观复制不能覆盖动态文本、值或跨度；负/非有限手工行高明确拒绝。</summary>
    [Fact]
    public void AppearanceDoesNotOverwriteContentOrSpans()
    {
        TableLayoutCell cell = new() { Text = "actual", NumericValue = 42, ColumnSpan = 3, RowSpan = 2 };
        MatrixAppearanceResolver.Apply(cell, new() { Text = "prototype", Expression = "bad", ColumnSpan = 1, RowSpan = 1, Background = "#123456" });
        Assert.Equal("actual", cell.Text); Assert.Equal(42, cell.NumericValue); Assert.Equal(3, cell.ColumnSpan); Assert.Equal(2, cell.RowSpan);
        Assert.Throws<ReportLayoutException>(() => MatrixAppearanceResolver.CreateRow([], new() { Height = double.NaN }, 0));
        Assert.Throws<ReportLayoutException>(() => MatrixAppearanceResolver.CreateRow([], new() { Height = -1 }, 0));
    }

    /// <summary>只恢复静态外观不代表支持自动测量、合并、子对象或未知行行为，严格模式必须拒绝。</summary>
    [Theory]
    [InlineData("auto")]
    [InlineData("span")]
    [InlineData("child")]
    [InlineData("row")]
    [InlineData("format")]
    public async Task ComplexNativeAppearanceRemainsExplicitlyUnsupported(string feature)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-appearance.frx");
        var xml = System.Xml.Linq.XDocument.Load(path);
        var matrix = xml.Descendants("MatrixObject").Single();
        var row = matrix.Elements("TableRow").First();
        var cell = row.Elements("TableCell").First();
        switch (feature)
        {
            case "auto": matrix.SetAttributeValue("AutoSize", "true"); break;
            case "span": cell.SetAttributeValue("ColSpan", 0); break;
            case "child": cell.Add(new System.Xml.Linq.XElement("PictureObject", new System.Xml.Linq.XAttribute("Name", "Nested"))); break;
            case "row": row.SetAttributeValue("CanBreak", "true"); break;
            case "format": cell.SetAttributeValue("Format", "UnknownDatePlugin"); break;
        }
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.ToString()));
        FrxReportTemplateSerializer serializer = new(); ReportLoadOptions options = new();
        var report = await serializer.ReadAsync(input, options);
        Assert.NotNull(Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]).Appearance);
        Assert.Equal("FRX_MATRIX_TEMPLATE_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>原生色值统一转换，不用平台主题/GDI+解析；非法字节和未知名字不变成错误颜色。</summary>
    [Theory]
    [InlineData("WhiteSmoke", "#f5f5f5")]
    [InlineData("Gainsboro", "#dcdcdc")]
    [InlineData("130, 180, 130", "#82b482")]
    [InlineData("128, 10, 20, 30", "#800a141e")]
    [InlineData("256, 20, 30", null)]
    [InlineData("UnknownCommercialColor", null)]
    public async Task NativeCellColorsAreNormalized(string native, string? expected)
    {
        string xml = $"<Report><ReportPage Name='Page'><ReportTitleBand Name='Title'><TableObject Name='Table'><TableColumn Width='30'/><TableRow Height='30'><TableCell Fill.Color='{native}' Text='value'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var table = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal(expected, table.Rows[0].Cells[0].Background);
    }

    /// <summary>固定原生模板以严格模式读取，避免用有损样式结果伪称已支持。</summary>
    private static async Task<ReportDocument> Read()
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-appearance.frx"));
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics); return report;
    }
    /// <summary>四记录生成两行两列与总计，运行时样式消费实际维度及聚合。</summary>
    private static Task<ReportLayoutDocument> Layout(ReportDocument report)
    {
        ReportExecutionContext context = new(); context.SetTable(new("Rows", Enumerable.Range(0, 4).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = "R" + index / 2, ["C"] = "C" + index % 2, ["V"] = index + 1 }))));
        BasicReportExpressionEvaluator evaluator = new(); return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
    /// <summary>提取唯一生产表格，不能在测试侧另造样式结果。</summary>
    private static TableLayoutContent Table(ReportLayoutDocument result) => Assert.IsType<TableLayoutContent>(Assert.Single(result.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
}

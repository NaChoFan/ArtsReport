using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Tables;

/// <summary>普通Table原生条件的严格拒绝、位置诊断及真实数据/保存重开门禁。</summary>
public sealed class TableHighlightCompatibilityTests
{
    /// <summary>未知或未实现规则不能无诊断导入；宽松模式恢复识别部分但明确告知无法完整往返。</summary>
    [Theory]
    [InlineData("unknown")] [InlineData("nested")] [InlineData("visible")] [InlineData("Underline")]
    [InlineData("Strikeout")] [InlineData("duplicate")] [InlineData("collection")]
    [InlineData("bad-bool")] [InlineData("bad-number")] [InlineData("nonfinite")]
    [InlineData("foreground")] [InlineData("background")] [InlineData("border-color")]
    [InlineData("border-lines")] [InlineData("negative-width")] [InlineData("unknown-child")]
    [InlineData("bad-font")] [InlineData("zero-font")] [InlineData("unknown-font-style")]
    public async Task UnsupportedHighlightReportsOriginalLocationAndStrictlyRejects(string feature)
    {
        var source = Source(); var highlight = source.Descendants("Highlight").Single(); var condition = highlight.Elements("Condition").First();
        switch (feature)
        {
            case "unknown": condition.SetAttributeValue("UnknownBehavior", true); break;
            case "nested": condition.Add(new XElement("Font")); break;
            case "visible": condition.SetAttributeValue("Visible", false); break;
            case "Underline": case "Strikeout": condition.SetAttributeValue("ApplyFont", true); condition.SetAttributeValue("Font", $"Arial, 10pt, style={feature}"); break;
            case "duplicate": highlight.Parent!.Add(new XElement(highlight)); break;
            case "collection": highlight.SetAttributeValue("Unknown", true); break;
            case "bad-bool": condition.SetAttributeValue("ApplyFill", "invalid"); break;
            case "bad-number": condition.SetAttributeValue("Border.Width", "oops"); break;
            case "nonfinite": condition.SetAttributeValue("Border.Width", "NaN"); break;
            case "foreground": condition.SetAttributeValue("ApplyTextFill", true); condition.SetAttributeValue("TextFill", "UnknownColor"); break;
            case "background": condition.SetAttributeValue("Fill", "Transparent"); break;
            case "border-color": condition.SetAttributeValue("ApplyBorder", true); condition.SetAttributeValue("Border.Color", "UnknownColor"); break;
            case "border-lines": condition.SetAttributeValue("ApplyBorder", true); condition.SetAttributeValue("Border.Lines", "128"); break;
            case "negative-width": condition.SetAttributeValue("ApplyBorder", true); condition.SetAttributeValue("Border.Width", "-1"); break;
            case "unknown-child": highlight.Add(new XElement("UnknownCondition")); break;
            case "bad-font": case "zero-font": case "unknown-font-style":
                condition.SetAttributeValue("ApplyFont", true);
                condition.SetAttributeValue("Font", feature switch { "bad-font" => "Arial, badpt", "zero-font" => "Arial, 0pt", _ => "Arial, 10pt, style=Unknown" }); break;
        }
        using MemoryStream input = Stream(source); ReportLoadOptions options = new(); var serializer = new FrxReportTemplateSerializer();
        await serializer.ReadAsync(input, options);
        var diagnostic = Assert.Single(options.Diagnostics); Assert.Equal("FRX_TABLE_HIGHLIGHT_UNSUPPORTED", diagnostic.Code);
        Assert.Contains("TableCell[AmountCell]/Highlight", diagnostic.Path); Assert.True(diagnostic.Line > 0); Assert.True(diagnostic.Column > 0);
        input.Position = 0; ReportLoadOptions strict = new() { RejectUnsupportedContent = true };
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, strict));
        Assert.Contains(diagnostic.Code, error.Message); Assert.Contains("AmountCell", error.Message); Assert.Single(strict.Diagnostics);
    }

    /// <summary>已关闭的样式仍保持不应用，不能因字体包含下划线而误判有效关闭标记。</summary>
    [Fact]
    public async Task DisabledFontDoesNotApplyUnsupportedInactiveFont()
    {
        var source = Source(); var condition = source.Descendants("Condition").First();
        condition.SetAttributeValue("ApplyFont", false); condition.SetAttributeValue("Font", "Arial, 10pt, style=Underline");
        using var input = Stream(source); var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics);
        var table = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>().Single();
        Assert.Null(table.Rows[0].Cells[0].ConditionalFormats[0].FontFamily);
    }

    /// <summary>内嵌表格不能把自己的行污染到外层Table，严格模式诊断内嵌对象实际位置。</summary>
    [Fact]
    public async Task NestedTableRowsAreNotImportedIntoOuterTable()
    {
        var source = Source(); source.Descendants("TableCell").Single().Add(new XElement("TableObject", new XAttribute("Name", "Nested"),
            new XElement("TableRow", new XElement("TableCell", new XAttribute("Text", "inner")))));
        using var input = Stream(source); var options = new ReportLoadOptions(); var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, options);
        TableObject table = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>().Single();
        Assert.Single(table.Rows); Assert.Single(table.Rows[0].Cells);
        var diagnostic = Assert.Single(options.Diagnostics); Assert.Equal("FRX_TABLE_CELL_CONTENT_UNSUPPORTED", diagnostic.Code); Assert.Contains("TableObject[Nested]", diagnostic.Path);
        input.Position = 0; await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>支持样本无诊断严格导入，三格式重开后真实两条记录独立应用默认前景、填充、字体及边框。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task SupportedTableHighlightsRoundTripAndUseActualRows(TemplateFormat format)
    {
        using var source = Stream(Source()); var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(source, options); Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", new[] { 1, 3 }.Select(value => new ReportDataRow(new Dictionary<string, object?> { ["Amount"] = value }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }) });
        var tables = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => component.Content).OfType<TableLayoutContent>().ToArray();
        Assert.Equal(2, tables.Length);
        var first = tables[0]!.Rows[0].Cells[0]; var second = tables[1]!.Rows[0].Cells[0];
        Assert.Equal("1", first.Text); Assert.Null(first.Background); Assert.Equal("Segoe UI", first.FontFamily); Assert.True(first.Bold);
        Assert.Equal("3", second.Text); Assert.Equal("#dcdcdc", second.Background); Assert.Equal("#ff0000", second.Foreground);
        Assert.Equal("Calibri", second.FontFamily); Assert.False(second.Bold); Assert.True(second.Italic);
        Assert.Equal(ReportBorderLines.All, second.BorderLines); Assert.Equal("#0000ff", second.BorderColor); Assert.Equal(2, second.BorderWidth);
    }

    /// <summary>读取仓库固定样本，不在测试中临时缩减商业样本以绕过诊断。</summary>
    private static XDocument Source() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-highlight.frx"));
    /// <summary>重新序列化后由生产读取器捕获实际XML行列号。</summary>
    private static MemoryStream Stream(XDocument source) => new(Encoding.UTF8.GetBytes(source.ToString()));
}

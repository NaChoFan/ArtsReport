using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.Xml.Linq;
using System.IO.Compression;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Scripting;
using ArtsReport.Export.Excel;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Text;

/// <summary>文本数值原生显示、原值导出、混合/隐藏规则及编辑事务回归。</summary>
public sealed class TextNativeNumberFormatTests
{
    /// <summary>三种原生格式×三种模板格式，纯表达式只求值一次并保存真实比例/数字。</summary>
    [Theory]
    [InlineData("Percent", TemplateFormat.Json)] [InlineData("Percent", TemplateFormat.Xml)] [InlineData("Percent", TemplateFormat.Frx)]
    [InlineData("Number", TemplateFormat.Json)] [InlineData("Number", TemplateFormat.Xml)] [InlineData("Number", TemplateFormat.Frx)]
    [InlineData("Currency", TemplateFormat.Json)] [InlineData("Currency", TemplateFormat.Xml)] [InlineData("Currency", TemplateFormat.Frx)]
    public async Task NativeTextFormatsRoundTripWithRawExcelNumber(string kind, TemplateFormat template)
    {
        var source = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-text-percent-format.frx"));
        var element = source.Descendants("TextObject").Single(); element.SetAttributeValue("Format", kind); if (kind == "Currency") element.SetAttributeValue("Format.PositivePattern", 2);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(source.ToString()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        IReportTemplateSerializer serializer = template switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0; report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var model = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]); Assert.NotNull(model.NumberFormat);
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["V"] = 0.123m })]));
        BasicReportExpressionEvaluator evaluator = new(); int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, runtime) => { calls++; return evaluator.Evaluate(expression, new() { ExecutionContext = runtime }); } });
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)); var text = Assert.IsType<TextLayoutContent>(component.Content);
        Assert.Equal(1, calls); Assert.Equal(kind switch { "Percent" => "12.30%", "Currency" => "USD 0.12", _ => "0.12" }, text.Text); Assert.Equal(0.123, text.NumericValue);
        byte[] output = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content; XlsxSchemaValidationTests.AssertValid(output);
        using ZipArchive zip = new(new MemoryStream(output), ZipArchiveMode.Read); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var sheet = XDocument.Load(sheetStream);
        Assert.Contains(sheet.Descendants(ns + "c"), cell => cell.Element(ns + "v")?.Value == "0.123" && ((string?)cell.Attribute("t") is null or "n"));
    }

    /// <summary>混合文本逐表达式格式化，零值隐藏仅去掉该值，不能登记一个虚假的总数值。</summary>
    [Fact]
    public void MixedTextPreservesPrefixAndZeroHiding()
    {
        TextObject source = new() { Text = "P:[Fields.V]/[Fields.Zero]", HideZeros = true, NumberFormat = Percent() }; int calls = 0;
        var component = new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (expression, _) => { calls++; return expression.Contains("Zero", StringComparison.Ordinal) ? 0m : 0.125m; } });
        var content = Assert.IsType<TextLayoutContent>(component.Content); Assert.Equal("P:12.50%/", content.Text); Assert.Null(content.NumericValue); Assert.Null(component.FormatString); Assert.Equal(2, calls);
    }

    /// <summary>原值隐藏、空值、字符串和关闭表达式必须保留原语义，不把显示文字强转为比例。</summary>
    [Theory]
    [InlineData("zero")] [InlineData("hide")] [InlineData("null")] [InlineData("string")] [InlineData("disabled")]
    public void OriginalTextSemanticsRemainIntact(string feature)
    {
        TextObject source = new() { Expression = "[Fields.V]", NumberFormat = Percent(), HideZeros = feature == "zero", HideValue = feature == "hide" ? "0.125" : "", NullValue = "N/A", AllowExpressions = feature != "disabled" };
        var component = new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => feature switch { "zero" => 0m, "null" => null, "string" => "0.125", _ => 0.125m } });
        var content = Assert.IsType<TextLayoutContent>(component.Content); Assert.Null(content.NumericValue);
        Assert.Equal(feature switch { "zero" or "hide" => "", "null" => "N/A", "string" => "0.125", _ => "[Fields.V]" }, content.Text);
    }

    /// <summary>文本配置事务复制独立格式，清除/恢复不改Excel代码。</summary>
    [Fact]
    public async Task TextFormatEditorCommandPreservesOtherFieldsAndUndo()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent); text.FormatString = "0.000%";
        var format = Percent(); state.SetTextNumberFormat(text, format); Assert.NotSame(format, text.NumberFormat); Assert.True(text.NumberFormat!.Percent);
        await state.UndoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Null(text.NumberFormat);
        await state.RedoAsync(); text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.True(text.NumberFormat!.Percent);
        state.SetTextNumberFormat(text, null); Assert.Equal("0.000%", text.FormatString); Assert.Null(text.NumberFormat);
        Assert.Throws<ArgumentException>(() => state.SetTextNumberFormat(text, new() { Percent = true, Currency = true }));
    }

    /// <summary>只有一个文本占位也属于纯表达式，默认/自定义括号只求值一次。</summary>
    [Theory]
    [InlineData("[Fields.V]", "[,]", "12.50%")]
    [InlineData("{Fields.V}", "{,}", "12.50%")]
    public void SingleInlinePlaceholderKeepsRawNumber(string value, string brackets, string expected)
    {
        TextObject source = new() { Text = value, Brackets = brackets, NumberFormat = Percent() }; int calls = 0;
        var component = new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => { calls++; return 0.125m; } });
        var content = Assert.IsType<TextLayoutContent>(component.Content); Assert.Equal(expected, content.Text); Assert.Equal(0.125, content.NumericValue); Assert.Equal(1, calls);
    }

    /// <summary>自定义符号的文本回退不登记比例；显式Excel格式可继续保留真实值，但不改变原生显示。</summary>
    [Fact]
    public void CustomSymbolFallbackAndExplicitExcelPriorityRemainSeparate()
    {
        TextObject source = new() { Expression = "test", NumberFormat = Percent() }; source.NumberFormat.PercentSymbol = "pct";
        var factory = new ReportComponentLayoutFactory(); ReportLayoutOptions options = new() { EvaluateExpression = (_, _) => 0.125m };
        var first = factory.Create(source, 0, options); Assert.Equal("12.50pct", Assert.IsType<TextLayoutContent>(first.Content).Text); Assert.Null(first.FormatString); Assert.Null(Assert.IsType<TextLayoutContent>(first.Content).NumericValue);
        source.FormatString = "0.000%";
        var second = factory.Create(source, 0, options); Assert.Equal("0.000%", second.FormatString); Assert.Equal(0.125, Assert.IsType<TextLayoutContent>(second.Content).NumericValue);
    }

    /// <summary>构造确定性非区域百分比样式。</summary>
    private static ReportNumberFormat Percent() => new() { Percent = true, UseLocale = false, DecimalDigits = 2, PositivePattern = 1, NegativePattern = 1 };
}

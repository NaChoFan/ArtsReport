using ArtsReport.Tests.Export.Excel;
using System.Globalization;
using System.Reflection;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Export.Excel;
using ArtsReport.Designer.WebAssembly.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Text;

/// <summary>百分比原生显示、原始比例、三格式往返及编辑器回归。</summary>
public sealed class NativePercentFormatTests
{
    /// <summary>12种负模式由.NET独立区域信息对照，Excel保留缩放运算百分号而不是引用为文字。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    public void NegativePatternsMatchNativeNumberFormatInfo(int pattern)
    {
        var format = Percent(); format.NegativePattern = pattern;
        var info = new NumberFormatInfo { PercentDecimalDigits = 2, PercentNegativePattern = pattern, PercentPositivePattern = 1 };
        Assert.Equal((-0.125m).ToString("P", info), ReportNumberFormatResolver.Format(-0.125m, format));
        string code = Assert.IsType<string>(ReportNumberFormatResolver.ExcelFormat(format));
        Assert.Equal(2, code.Count(character => character == '%')); Assert.DoesNotContain("\"%\"", code);
        Assert.True(ReportNumberFormatResolver.TryGetNumericValue(-0.125m, out double raw)); Assert.Equal(-0.125, raw);
    }

    /// <summary>四种正模式显示位置保留，不把百分比格式当作货币模式。</summary>
    [Theory]
    [InlineData(0, "12.50 %")] [InlineData(1, "12.50%")] [InlineData(2, "%12.50")] [InlineData(3, "% 12.50")]
    public void PositivePatternsPreservePlacement(int pattern, string expected)
    {
        var format = Percent(); format.PositivePattern = pattern;
        Assert.Equal(expected, ReportNumberFormatResolver.Format(0.125m, format));
        Assert.Contains('%', ReportNumberFormatResolver.ExcelFormat(format)!);
    }

    /// <summary>区域模式沿用实际百分比字段，小数位明确覆盖；不改变原区域快照。</summary>
    [Theory]
    [InlineData("en-US")] [InlineData("de-DE")] [InlineData("fr-FR")] [InlineData("ja-JP")]
    public void LocaleUsesPercentFields(string name)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            var format = new ReportNumberFormat { Percent = true, UseLocale = true, DecimalDigits = 3 };
            var info = (NumberFormatInfo)CultureInfo.CurrentCulture.NumberFormat.Clone(); info.PercentDecimalDigits = 3;
            Assert.Equal((-0.12345m).ToString("P", info), ReportNumberFormatResolver.Format(-0.12345m, format));
            Assert.Contains(".000", ReportNumberFormatResolver.ExcelFormat(format));
            Assert.Equal("0.125", ReportNumberFormatResolver.Format("0.125", format));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>自定义百分比符号及非标准分隔符无法在Excel保持真实比例时，明确文本回退。</summary>
    [Theory]
    [InlineData("pct")] [InlineData("")] [InlineData("٪")]
    public void CustomSymbolsFallBackWithoutChangingRawValue(string symbol)
    {
        var format = Percent(); format.PercentSymbol = symbol;
        Assert.Equal("12.50" + symbol, ReportNumberFormatResolver.Format(0.125m, format));
        Assert.Null(ReportNumberFormatResolver.ExcelFormat(format));
        format.PercentSymbol = "%"; format.DecimalSeparator = ":";
        Assert.Null(ReportNumberFormatResolver.ExcelFormat(format));
    }

    /// <summary>互斥类型和百分比模式范围在Core统一拒绝，不让区域模式掩盖类型冲突。</summary>
    [Theory]
    [InlineData("conflict")] [InlineData("positive")] [InlineData("negative")] [InlineData("symbol")]
    public void InvalidPercentSettingsAreRejected(string feature)
    {
        var format = Percent();
        if (feature == "conflict") { format.Currency = true; format.UseLocale = true; }
        else if (feature == "positive") format.PositivePattern = 4;
        else if (feature == "negative") format.NegativePattern = 12;
        else format.PercentSymbol = null!;
        Assert.NotNull(format.GetValidationError()); Assert.Throws<ReportLayoutException>(() => ReportNumberFormatResolver.Format(0.125, format));
    }

    /// <summary>固定原生Matrix样本三格式后保留百分比配置，XLSX数值仍为原始-0.125而非显示-12.5。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task MatrixPercentRoundTripsAndExportsOriginalRatio(TemplateFormat kind)
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-percent-format.frx"));
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = kind switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.True(matrix.Appearance!.Detail.Detail.NumberFormat!.Percent); Assert.False(matrix.Appearance.Detail.Detail.NumberFormat.Currency);
        var context = new ReportExecutionContext(); context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["R"] = "A", ["C"] = "B", ["V"] = -0.125m })]));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }) });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        Assert.Equal("-12.50%", table.Rows[1].Cells[1].Text); Assert.Equal(-0.125, table.Rows[1].Cells[1].NumericValue);
        byte[] content = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content;
        XlsxSchemaValidationTests.AssertValid(content);
        using ZipArchive zip = new(new MemoryStream(content), ZipArchiveMode.Read); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var stylesStream = zip.GetEntry("xl/styles.xml")!.Open(); var styles = XDocument.Load(stylesStream);
        Assert.Contains(styles.Descendants(ns + "numFmt"), element => ((string?)element.Attribute("formatCode"))?.Contains("0.00%", StringComparison.Ordinal) == true);
        using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var sheet = XDocument.Load(sheetStream);
        Assert.Contains(sheet.Descendants(ns + "c"), cell => cell.Element(ns + "v")?.Value == "-0.125" && ((string?)cell.Attribute("t") is null or "n"));
    }

    /// <summary>界面类型切换、符号空串及重置保持百分比类型并发送独立副本。</summary>
    [Fact]
    public async Task EditorPreservesPercentAndRepairsPatternOnTypeSwitch()
    {
        ReportNumberFormat original = new() { Currency = true, UseLocale = false, NegativePattern = 15 };
        List<ReportNumberFormat?> changes = []; ReportNumberFormatEditor editor = new();
        typeof(ReportNumberFormatEditor).GetProperty("Value")!.SetValue(editor, original);
        typeof(ReportNumberFormatEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create<ReportNumberFormat?>(new object(), value => changes.Add(value)));
        var commit = typeof(ReportNumberFormatEditor).GetMethod("CommitAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = "Percent" }, "Kind"])!;
        var percent = Assert.Single(changes)!; Assert.True(percent.Percent); Assert.False(percent.Currency); Assert.Equal(0, percent.NegativePattern); Assert.True(original.Currency);
        typeof(ReportNumberFormatEditor).GetProperty("Value")!.SetValue(editor, percent);
        await (Task)commit.Invoke(editor, [new ChangeEventArgs { Value = "" }, nameof(ReportNumberFormat.PercentSymbol)])!; Assert.Equal("", changes[^1]!.PercentSymbol);
        await (Task)typeof(ReportNumberFormatEditor).GetMethod("ResetAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
        Assert.True(changes[^1]!.Percent); Assert.False(changes[^1]!.Currency);
    }

    /// <summary>普通Table百分比表达式只求值一次，显式Excel代码优先，不能把原始比例预乘100。</summary>
    [Theory]
    [InlineData(null)] [InlineData("0.000%")]
    public void OrdinaryTablePreservesRatioAndExplicitExcelFormat(string? excelFormat)
    {
        var table = new TableObject { Rows = [new() { Cells = [new() { Expression = "[Fields.V]", NumberFormat = Percent(), FormatString = excelFormat }] }] };
        int calls = 0;
        var component = new ReportComponentLayoutFactory().Create(table, 0, new() { EvaluateExpression = (_, _) => { calls++; return 0.125m; } });
        var cell = Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Cells[0];
        Assert.Equal(1, calls); Assert.Equal("12.50%", cell.Text); Assert.Equal(0.125, cell.NumericValue);
        if (excelFormat is not null) Assert.Equal(excelFormat, cell.FormatString); else Assert.Contains("0.00%", cell.FormatString);
    }

    /// <summary>真实数字格式编辑器呈现百分比及专用符号/模式，不混成货币字段。</summary>
    [Fact]
    public async Task PercentEditorRendersSpecificFields()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<ReportNumberFormatEditor>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Value"] = Percent() }));
            string html = System.Net.WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("百分比符号", html); Assert.Contains("value=\"Percent\"", html); Assert.Contains("n- %", html);
            Assert.Contains("原始小数乘以 100", html);
            Assert.Contains("0.85 显示为 85%", html);
            Assert.DoesNotContain("<label>货币符号", html);
        });
    }

    /// <summary>构造明确非区域百分比配置，不读取测试宿主区域默认。</summary>
    private static ReportNumberFormat Percent() => new() { Percent = true, UseLocale = false, DecimalDigits = 2, PositivePattern = 1, NegativePattern = 1 };
}

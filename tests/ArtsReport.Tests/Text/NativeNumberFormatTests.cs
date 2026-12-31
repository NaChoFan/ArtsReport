using ArtsReport.Tests.Export.Excel;
using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Scripting;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Text;

/// <summary>原生Number/Currency显示、三格式往返和真实聚合/Excel数值链路回归。</summary>
public sealed class NativeNumberFormatTests
{
    /// <summary>全部货币负数模式与.NET区域信息独立对照；区域模式只覆盖小数位。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)] [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    public void CurrencyNegativePatternsMatchNativeContract(int pattern)
    {
        ReportNumberFormat format = new() { Currency = true, UseLocale = false, DecimalDigits = 3, CurrencySymbol = "USD", NegativePattern = pattern, PositivePattern = 3 };
        NumberFormatInfo info = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        info.CurrencySymbol = "USD"; info.CurrencyDecimalDigits = 3; info.CurrencyNegativePattern = pattern; info.CurrencyPositivePattern = 3;
        Assert.Equal((-1234.5d).ToString("C", info), ReportNumberFormatResolver.Format(-1234.5d, format));
        Assert.Equal(1234.5d.ToString("C", info), ReportNumberFormatResolver.Format(1234.5d, format));
        Assert.Contains("USD", ReportNumberFormatResolver.ExcelFormat(format));
        Assert.Contains("#,##0.000", ReportNumberFormatResolver.ExcelFormat(format));
    }

    /// <summary>四种货币正数模式独立匹配区域契约，Excel代码同时保留同一符号与小数位。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void CurrencyPositivePatternsMatchContract(int pattern)
    {
        ReportNumberFormat format = new() { Currency = true, UseLocale = false, DecimalDigits = 2, CurrencySymbol = "USD", PositivePattern = pattern };
        NumberFormatInfo info = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        info.CurrencySymbol = "USD"; info.CurrencyPositivePattern = pattern;
        Assert.Equal(1234.5d.ToString("C", info), ReportNumberFormatResolver.Format(1234.5d, format));
        Assert.Contains("USD", ReportNumberFormatResolver.ExcelFormat(format));
    }

    /// <summary>普通数全部负数模式以及不分组配置正确，不把负模式固定为减号。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void NumberNegativePatternsMatchContract(int pattern)
    {
        ReportNumberFormat format = new() { UseLocale = false, DecimalDigits = 1, NegativePattern = pattern, GroupSeparator = "" };
        NumberFormatInfo info = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        info.NumberDecimalDigits = 1; info.NumberNegativePattern = pattern; info.NumberGroupSeparator = "";
        Assert.Equal((-1234.5d).ToString("N", info), ReportNumberFormatResolver.Format(-1234.5d, format));
        Assert.DoesNotContain("#,##", ReportNumberFormatResolver.ExcelFormat(format));
    }

    /// <summary>UseLocale不应用配置符号/分隔符/模式，但明确小数位仍生效，区域上下文不被格式化修改。</summary>
    [Theory]
    [InlineData("en-US")] [InlineData("de-DE")] [InlineData("ja-JP")] [InlineData("")]
    public void LocaleUsesCultureWithExplicitDecimalDigits(string cultureName)
    {
        CultureInfo old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            ReportNumberFormat format = new() { Currency = true, DecimalDigits = 3, CurrencySymbol = "ignored", DecimalSeparator = "ignored", NegativePattern = 99 };
            NumberFormatInfo info = (NumberFormatInfo)CultureInfo.CurrentCulture.NumberFormat.Clone(); info.CurrencyDecimalDigits = 3;
            Assert.Equal((-1234.5d).ToString("C", info), ReportNumberFormatResolver.Format(-1234.5d, format));
            Assert.Same(CultureInfo.GetCultureInfo(cultureName), CultureInfo.CurrentCulture);
            Assert.NotNull(ReportNumberFormatResolver.ExcelFormat(format));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    /// <summary>关闭区域模式不能继承宿主自定义负号；区域模式则保留该负号并写出Excel字面量。</summary>
    [Fact]
    public void NonLocaleDoesNotInheritHostNegativeSign()
    {
        CultureInfo old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo custom = new("en-US");
            custom.NumberFormat.NegativeSign = "minus";
            custom.NumberFormat.CurrencyNegativePattern = 1;
            CultureInfo.CurrentCulture = custom;
            ReportNumberFormat format = new() { Currency = true, UseLocale = false, DecimalDigits = 2, CurrencySymbol = "USD", NegativePattern = 1 };
            Assert.Equal("-USD1,234.50", ReportNumberFormatResolver.Format(-1234.5d, format));
            Assert.NotNull(ReportNumberFormatResolver.ExcelFormat(format));
            format.UseLocale = true;
            Assert.Contains("minus", ReportNumberFormatResolver.Format(-1234.5d, format));
            Assert.Contains("\"minus\"", ReportNumberFormatResolver.ExcelFormat(format));
            Assert.Equal("minus", custom.NumberFormat.NegativeSign);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    /// <summary>无法可靠转Excel代码的任意分隔符保留显示文字，不将错误格式应用于原始数值。</summary>
    [Fact]
    public void ArbitrarySeparatorsDoNotGenerateFalseExcelFormat()
    {
        ReportNumberFormat format = new() { UseLocale = false, DecimalDigits = 2, DecimalSeparator = "·", GroupSeparator = "_", NegativePattern = 1 };
        Assert.Equal("1_234·50", ReportNumberFormatResolver.Format(1234.5, format));
        Assert.Null(ReportNumberFormatResolver.ExcelFormat(format));
        Assert.Throws<ReportLayoutException>(() => ReportNumberFormatResolver.Format(1, new() { DecimalDigits = -1 }));
        Assert.Equal("1234.50", ReportNumberFormatResolver.Format("1234.50", format));
        Assert.Equal("", ReportNumberFormatResolver.Format(null, format));
        Assert.Throws<ReportLayoutException>(() => ReportNumberFormatResolver.Format(double.PositiveInfinity, format));
        Assert.False(ReportNumberFormatResolver.TryGetNumericValue("1234.50", out _));
    }

    /// <summary>普通表格原生货币字段只求值一次；分隔符、货币模式、真实原值和生成Excel格式同时贯通。</summary>
    [Fact]
    public async Task NativeTableCurrencyEvaluatesOnceAndPreservesNumericValue()
    {
        string xml = "<Report><ReportPage Name='Page'><ReportTitleBand Name='Title' Height='80'><TableObject Name='Table' Width='200' Height='40'><TableColumn Width='200'/><TableRow Height='40'><TableCell Text='[Rows.V]' Format='Currency' Format.UseLocale='false' Format.DecimalDigits='2' Format.CurrencySymbol='EUR' Format.DecimalSeparator=',' Format.GroupSeparator='.' Format.PositivePattern='3' Format.NegativePattern='8'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        int evaluations = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => { evaluations++; return -1234.5m; } });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        var cell = Assert.Single(Assert.Single(table.Rows).Cells);
        Assert.Equal(1, evaluations); Assert.Equal("-1.234,50 EUR", cell.Text); Assert.Equal(-1234.5, cell.NumericValue);
        Assert.Contains("[$-407]", cell.FormatString);
        AssertNativeExcel((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content, "EUR", 2);
    }

    /// <summary>非法数值显示配置在模板校验中定位到角色，运行时同样拒绝，避免预览和校验使用不同范围。</summary>
    [Theory]
    [InlineData(-1, 0, 0)] [InlineData(100, 0, 0)] [InlineData(2, 4, 0)] [InlineData(2, 0, 16)]
    public void InvalidFormatIsLocatedBeforePreview(int digits, int positive, int negative)
    {
        ReportNumberFormat invalid = new() { Currency = true, UseLocale = false, DecimalDigits = digits, PositivePattern = positive, NegativePattern = negative };
        MatrixObject matrix = new() { Name = "Matrix", Width = 60, Height = 20, RowExpression = "R", ColumnExpression = "C", ValueExpression = "V",
            Appearance = new() { Detail = new() { Detail = new() { NumberFormat = invalid } } } };
        ReportDocument report = new() { Pages = [new() { Name = "Page", Bands = [new() { Name = "Title", Height = 30, Components = [matrix] }] }] };
        var issue = Assert.Single(new ArtsReport.Designer.Abstractions.ReportTemplateValidator().Validate(report), item => item.Code == "MATRIX_NUMBER_FORMAT_INVALID");
        Assert.Equal(matrix.Id, issue.ObjectId); Assert.EndsWith("/外观/明细/明细列", issue.Path);
        Assert.Throws<ReportLayoutException>(() => ReportNumberFormatResolver.Format(1, invalid));
    }

    /// <summary>原生Matrix单元格格式消费真实聚合；三格式重开保留原生配置及Excel数值，独立显示格式仍可覆盖。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task MatrixNativeCurrencySurvivesAllFormats(TemplateFormat format)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-number-format.frx");
        var xml = System.Xml.Linq.XDocument.Load(path);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.ToString()));
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("USD", matrix.Appearance!.Detail.Detail.NumberFormat!.CurrencySymbol);
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["R"] = "A", ["C"] = "B", ["V"] = -1234.5m })]));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        var table = Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
        Assert.Equal("-USD 1,234.500", table.Rows[1].Cells[1].Text);
        Assert.Equal(-1234.5, table.Rows[1].Cells[1].NumericValue);
        Assert.Contains("#,##0.000", table.Rows[1].Cells[1].FormatString);
        AssertNativeExcel((await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content, "USD", 3);
    }

    /// <summary>独立读取生产XLSX：聚合必须以数值而非文本保存，样式必须引用真实原生格式码。</summary>
    private static void AssertNativeExcel(byte[] content, string currency, int digits)
    {
        XlsxSchemaValidationTests.AssertValid(content);
        using System.IO.Compression.ZipArchive zip = new(new MemoryStream(content), System.IO.Compression.ZipArchiveMode.Read);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream stylesStream = zip.GetEntry("xl/styles.xml")!.Open();
        var styles = System.Xml.Linq.XDocument.Load(stylesStream);
        string code = Assert.Single(styles.Descendants(ns + "numFmt"), item =>
            ((string?)item.Attribute("formatCode"))?.Contains(currency, StringComparison.Ordinal) == true).Attribute("formatCode")!.Value;
        Assert.Contains("#,##0." + new string('0', digits), code);
        using Stream sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var sheet = System.Xml.Linq.XDocument.Load(sheetStream);
        Assert.Contains(sheet.Descendants(ns + "c"), cell => cell.Element(ns + "v")?.Value == "-1234.5" &&
            ((string?)cell.Attribute("t") is null or "n"));
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>用Layout真实生成的Excel码检查ODS区域与多段原生数字样式，显示预期独立来自.NET NumberFormatInfo。</summary>
public sealed class OdsNumericFormatTests
{
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>33种原生负数模式都必须保留可选择的正负样式及数值，不只为当前负值固化显示。</summary>
    /// <param name="kind">普通数、货币或百分比。</param>
    /// <param name="pattern">对应.NET负数模式。</param>
    [Theory]
    [InlineData("number", 0)] [InlineData("number", 1)] [InlineData("number", 2)] [InlineData("number", 3)] [InlineData("number", 4)]
    [InlineData("currency", 0)] [InlineData("currency", 1)] [InlineData("currency", 2)] [InlineData("currency", 3)]
    [InlineData("currency", 4)] [InlineData("currency", 5)] [InlineData("currency", 6)] [InlineData("currency", 7)]
    [InlineData("currency", 8)] [InlineData("currency", 9)] [InlineData("currency", 10)] [InlineData("currency", 11)]
    [InlineData("currency", 12)] [InlineData("currency", 13)] [InlineData("currency", 14)] [InlineData("currency", 15)]
    [InlineData("percent", 0)] [InlineData("percent", 1)] [InlineData("percent", 2)] [InlineData("percent", 3)]
    [InlineData("percent", 4)] [InlineData("percent", 5)] [InlineData("percent", 6)] [InlineData("percent", 7)]
    [InlineData("percent", 8)] [InlineData("percent", 9)] [InlineData("percent", 10)] [InlineData("percent", 11)]
    public async Task LayoutGeneratedPositiveNegativePatternsRemainNative(string kind, int pattern)
    {
        ReportNumberFormat format = new() { UseLocale = false, Currency = kind == "currency", Percent = kind == "percent",
            DecimalDigits = 2, CurrencySymbol = "USD", PositivePattern = 3, NegativePattern = pattern };
        NumberFormatInfo expectedInfo = new() { CurrencySymbol = "USD", CurrencyPositivePattern = 3,
            CurrencyNegativePattern = kind == "currency" ? pattern : 1, NumberNegativePattern = kind == "number" ? pattern : 1,
            PercentPositivePattern = 3, PercentNegativePattern = kind == "percent" ? pattern : 0 };
        string specifier = kind == "currency" ? "C2" : kind == "percent" ? "P2" : "N2";
        string code = Assert.IsType<string>(ReportNumberFormatResolver.ExcelFormat(format));
        foreach (double value in kind == "percent" ? new[] { -0.125, 0, 0.125 } : new[] { -1234.5, 0, 1234.5 })
        {
            string expected = value.ToString(specifier, expectedInfo);
            XDocument content = await ExportAsync(code, value, expected); XElement cell = DataCell(content), root = DataStyle(content, cell);
            Assert.Equal("float", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), cell.Attribute(Office + "value")?.Value);
            Assert.Equal(expected, PreparedText(cell)); Assert.Equal(expected, ProbeFixedNumericStyle(content, root, value));
            XElement map = Assert.Single(root.Elements(Style + "map")); Assert.Equal("value()>=0", map.Attribute(Style + "condition")?.Value);
            XElement positive = FindStyle(content, map.Attribute(Style + "apply-style-name")!.Value);
            Assert.Equal(root.Name, positive.Name); Assert.Equal("true", positive.Attribute(Style + "volatile")?.Value); Assert.Equal(Style + "map", root.Elements().Last().Name);
        }
    }

    /// <summary>实际区域码保留在每个数据样式中；不会把德国/法国分隔符当成固定美国格式。</summary>
    /// <param name="name">上游原生数字格式区域。</param>
    [Theory]
    [InlineData("en-US")] [InlineData("de-DE")] [InlineData("fr-FR")]
    public async Task LayoutLocaleIsPreservedInBothSections(string name)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name); ReportNumberFormat format = new() { Currency = true, DecimalDigits = 2 };
            string expected = (-1234.5).ToString("C2", CultureInfo.CurrentCulture);
            XDocument content = await ExportAsync(ReportNumberFormatResolver.ExcelFormat(format)!, -1234.5, expected);
            XElement root = DataStyle(content, DataCell(content)); Assert.Equal(name, OdsPackageTestReader.CultureName(root));
            Assert.Equal(expected, ProbeFixedNumericStyle(content, root, -1234.5)); Assert.Equal(name, CultureInfo.CurrentCulture.Name);
            XElement map = Assert.Single(root.Elements(Style + "map")); Assert.Equal(name, OdsPackageTestReader.CultureName(FindStyle(content, map.Attribute(Style + "apply-style-name")!.Value)));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>三段格式的零值为默认样式，正负条件保留，两轴不会因当前值固化。</summary>
    /// <param name="value">选择不同段的原值。</param>
    /// <param name="expected">该值预期显示。</param>
    [Theory]
    [InlineData(12.3, "12.3")] [InlineData(-12.3, "(12.3)")] [InlineData(0, "零值")]
    public async Task ThreeSectionsKeepPositiveNegativeAndLiteralZero(double value, string expected)
    {
        XDocument content = await ExportAsync("0.0;(0.0);\"零值\"", value, expected); XElement root = DataStyle(content, DataCell(content));
        Assert.Equal(new[] { "value()>0", "value()<0" }, root.Elements(Style + "map").Select(e => e.Attribute(Style + "condition")!.Value));
        Assert.Equal("零值", root.Element(Number + "text")?.Value); Assert.Equal(expected, ProbeFixedNumericStyle(content, root, value));
    }

    /// <summary>空负数段明确隐藏显示但保留原数值，不能恢复默认负数码或吞掉数据。</summary>
    [Fact]
    public async Task EmptyNegativeSectionIsAnExplicitBlankStyle()
    {
        XDocument content = await ExportAsync("0.00;", -12.5, ""); XElement cell = DataCell(content), root = DataStyle(content, cell);
        Assert.Equal("-12.5", cell.Attribute(Office + "value")?.Value); Assert.Null(root.Element(Number + "number"));
        Assert.NotNull(root.Element(Number + "text")); Assert.Equal("", root.Element(Number + "text")?.Value);
        Assert.Equal("", ProbeFixedNumericStyle(content, root, -12.5));
    }

    /// <summary>引号中的分号/百分号与转义符属于文字；普通负数颜色独立于数值内容。</summary>
    [Fact]
    public async Task QuotedSemicolonAndPercentDoNotBecomeSectionsOrScaling()
    {
        XDocument content = await ExportAsync("\"U;SD \"0.00\"%\";[Red](\"U;SD \"0.00\"%\")", -12.5, "(U;SD 12.50%)");
        XElement root = DataStyle(content, DataCell(content)); Assert.Equal(Number + "number-style", root.Name);
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("#FF0000", root.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value);
        Assert.Equal("(U;SD 12.50%)", ProbeFixedNumericStyle(content, root, -12.5));
    }

    /// <summary>上游货币符号可含引号/反斜杠/分号和XML符号，真实生成码必须整体保留。</summary>
    [Fact]
    public async Task LayoutEscapedCurrencySymbolRemainsLiteral()
    {
        const string symbol = "U;\"\\&< >";
        ReportNumberFormat format = new() { UseLocale = false, Currency = true, CurrencySymbol = symbol, DecimalDigits = 2, NegativePattern = 0 };
        NumberFormatInfo info = new() { CurrencySymbol = symbol, CurrencyNegativePattern = 0 };
        string expected = (-12.5).ToString("C2", info);
        XDocument content = await ExportAsync(ReportNumberFormatResolver.ExcelFormat(format)!, -12.5, expected);
        Assert.Equal(expected, PreparedText(DataCell(content))); Assert.Equal(expected, ProbeFixedNumericStyle(content, DataStyle(content, DataCell(content)), -12.5));
    }

    /// <summary>同书多个值和表格/文字共同引用同一完整条件定义，不能按首个值缓存成单段。</summary>
    [Fact]
    public async Task RepeatedFormatsAcrossNativeTextAndTableShareOneConditionalStyle()
    {
        const string code = "[$-409]0.00;[$-409](0.00)";
        ReportLayoutDocument layout = Layout(code, 0, "0.00");
        layout.Pages[0].Bands[0].Components.Add(new() { Bounds = new(0, 8, 100, 8), Content = new TableLayoutContent
        { ColumnWidths = [50, 50], Rows = [new() { Height = 8, Cells = [new() { Text = "1.00", NumericValue = 1, FormatString = code }, new() { Text = "(1.00)", NumericValue = -1, FormatString = code }] }] } });
        XDocument content = Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        XElement[] cells = content.Descendants(Table + "table-cell").Where(e => e.Attribute(Office + "value-type") is not null).ToArray();
        Assert.Equal(3, cells.Length);
        string name = Assert.Single(cells.Select(cell => DataStyle(content, cell).Attribute(Style + "name")!.Value).Distinct());
        Assert.Single(FindStyle(content, name).Elements(Style + "map")); Assert.Equal(2, content.Descendants(Number + "number-style").Count());
    }

    /// <summary>可选小数和整数前导零使用原生最少/最多位数，而非把显示文字固定到样式里。</summary>
    [Fact]
    public async Task OptionalDecimalsAndLeadingZerosAreNativeAttributes()
    {
        XDocument content = await ExportAsync("0000.0##", 12.3, "0012.3"); XElement number = DataStyle(content, DataCell(content)).Element(Number + "number")!;
        Assert.Equal("4", number.Attribute(Number + "min-integer-digits")?.Value); Assert.Equal("3", number.Attribute(Number + "decimal-places")?.Value);
        Assert.Equal("1", number.Attribute(Number + "min-decimal-places")?.Value);
    }

    /// <summary>尾部两个逗号用原生display-factor除以百万，原始数值不预先缩小。</summary>
    [Fact]
    public async Task ThousandsScalingRetainsRawNumberAndNativeFactor()
    {
        XDocument content = await ExportAsync("0.00,,\"M\"", 12345678.9, "12.35M"); XElement cell = DataCell(content), root = DataStyle(content, cell);
        Assert.Equal("1000000", root.Element(Number + "number")?.Attribute(Number + "display-factor")?.Value);
        Assert.Equal("12345678.9", cell.Attribute(Office + "value")?.Value); Assert.Equal("12.35M", ProbeFixedNumericStyle(content, root, 12345678.9));
    }

    /// <summary>旧四种单段数字码的原生关键属性与层级保持，不添加新条件或区域回退。</summary>
    /// <param name="code">第4轮已有数字码。</param>
    /// <param name="kind">原数据样式类型。</param>
    [Theory]
    [InlineData("0", "number-style")] [InlineData("0.00", "number-style")]
    [InlineData("#,##0.00", "number-style")] [InlineData("0.00%", "percentage-style")]
    public async Task LegacySingleSectionMarkupKeepsItsContract(string code, string kind)
    {
        XDocument content = await ExportAsync(code, 1, "1"); XElement root = DataStyle(content, DataCell(content));
        Assert.Equal(Number + kind, root.Name); Assert.Empty(root.Elements(Style + "map")); Assert.Null(root.Attribute(Number + "rfc-language-tag"));
        XElement number = root.Element(Number + "number")!; Assert.Equal("1", number.Attribute(Number + "min-integer-digits")?.Value);
        Assert.Null(number.Attribute(Number + "min-decimal-places")); Assert.Null(number.Attribute(Number + "display-factor")); Assert.Equal(3, number.Attributes().Count());
    }

    /// <summary>未支持的复杂指令和畸形代码仍明确拒绝，不能从分号切片后只保留第一个有效段。</summary>
    /// <param name="code">未知或畸形码。</param>
    [Theory]
    [InlineData("0.00;\"broken")] [InlineData("0.00\\")] [InlineData("0.0.0")]
    [InlineData("[$-FFFFFF]0.00")] [InlineData("[Unknown]0.00")] [InlineData("0.00%%")]
    [InlineData("0.00;0.00;0.00;@;extra")] [InlineData("[>10][<20]0.00;0.00")]
    public async Task InvalidOrPendingCodeIsRejected(string code) => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code, 1, "保留"));

    /// <summary>正式Prepare生成真实的区域双段格式，并由Report导出原生数值、条件与原显示。</summary>
    [Fact]
    public async Task FormalPrepareNumberFormatReachesNativeOds()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"parameters":[{"name":"Amount"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","name":"Amount","width":100,"height":10,"expression":"[Parameters.Amount]","numberFormat":{"useLocale":false,"decimalDigits":2,"negativePattern":0}}]}]}]}
            """, "test.json");
        report.SetParameter("Amount", -1234.5); await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument content = Read(output.ToArray());
        XElement cell = DataCell(content), root = DataStyle(content, cell);
        Assert.Equal("-1234.5", cell.Attribute(Office + "value")?.Value); Assert.Equal("(1,234.50)", PreparedText(cell));
        Assert.Equal("(1,234.50)", ProbeFixedNumericStyle(content, root, -1234.5)); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>未知多段格式渲染失败时正式文件出口不覆盖原文件。</summary>
    [Fact]
    public async Task InvalidMultiSectionCodePreservesExistingFile()
    {
        ReportLayoutDocument layout = Layout("0.00;[Unknown]0.00", 1, "原显示"); using MemoryStream prepared = new();
        await new FpxPreparedLayoutWriter().WriteAsync(prepared, layout, "无效格式合成"); prepared.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(prepared);
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-number-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old");
            await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, path));
            Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>仅用原生ODF条件和固定小数属性核对所声明显示，不是Office或完整ODF渲染器。</summary>
    private static string ProbeFixedNumericStyle(XDocument content, XElement root, double value)
    {
        foreach (XElement map in root.Elements(Style + "map"))
        {
            bool applies = map.Attribute(Style + "condition")?.Value switch { "value()>=0" => value >= 0, "value()>0" => value > 0, "value()<0" => value < 0, _ => throw new InvalidDataException("非本测试的条件规则。") };
            if (applies) { root = FindStyle(content, map.Attribute(Style + "apply-style-name")!.Value); break; }
        }
        string? locale = OdsPackageTestReader.CultureName(root);
        CultureInfo culture = locale is null ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale);
        StringBuilder result = new();
        foreach (XElement element in root.Elements())
        {
            if (element.Name == Number + "text") result.Append(element.Value);
            if (element.Name != Number + "number") continue;
            int digits = (int)element.Attribute(Number + "decimal-places")!;
            double factor = (double?)element.Attribute(Number + "display-factor") ?? 1;
            double absolute = Math.Abs(value) / factor * (root.Name == Number + "percentage-style" ? 100 : 1);
            result.Append(absolute.ToString((element.Attribute(Number + "grouping")?.Value == "true" ? "N" : "F") + digits, culture));
        }
        return result.ToString();
    }

    /// <summary>按实际单元格引用取数据样式，避免断言未被使用的孤立样式。</summary>
    private static XElement DataStyle(XDocument content, XElement cell)
    {
        XElement style = FindStyle(content, cell.Attribute(Table + "style-name")!.Value);
        return FindStyle(content, style.Attribute(Style + "data-style-name")!.Value);
    }

    /// <summary>所有样式名必须唯一且被引用。</summary>
    private static XElement FindStyle(XDocument content, string name) => content.Descendants().Single(e => e.Attribute(Style + "name")?.Value == name);

    /// <summary>读取实际业务值锚点。</summary>
    private static XElement DataCell(XDocument content) => content.Descendants(Table + "table-cell").Single(e => e.Attribute(Office + "value-type") is not null);

    /// <summary>ODF空格由text:s表达，不能以XElement.Value遗漏空白后误判显示丢失。</summary>
    private static string PreparedText(XElement cell)
    {
        XElement paragraph = new(cell.Element(Text + "p")!);
        foreach (XElement space in paragraph.Descendants(Text + "s").ToArray()) space.ReplaceWith(new XText(new string(' ', (int?)space.Attribute(Text + "c") ?? 1)));
        return paragraph.Value;
    }

    /// <summary>使用准备布局中的真实格式和原始double，完全不从显示文字猜数。</summary>
    private static ReportLayoutDocument Layout(string code, double value, string display) => new() { Pages = [new() { Width = 120, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), SourceName = "SyntheticNumber", Bounds = new(0, 0, 100, 8), FormatString = code, Content = new TextLayoutContent { Text = display, NumericValue = value } }] }] }] };

    /// <summary>经实际导出器回读本次原生包。</summary>
    private static async Task<XDocument> ExportAsync(string code, double value, string display) => Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code, value, display) })).Content);

    /// <summary>只读加载完整ODS包中的原生内容。</summary>
    private static XDocument Read(byte[] bytes)
    {
        return OdsPackageTestReader.Read(bytes);
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>原生科学计数与工程计数须保留指数规则和原始float，不用准备文字替代可编辑数值。</summary>
public sealed class OdsScientificFormatTests
{
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>整数占位总数定义工程间隔，0定义最少位数，指数正号与小数可选位独立保存。</summary>
    /// <param name="code">Excel科学代码。</param>
    /// <param name="interval">有效指数间隔。</param>
    /// <param name="integer">最少整数位。</param>
    /// <param name="decimals">最大小数位。</param>
    /// <param name="minimum">最少小数位。</param>
    /// <param name="exponent">最少指数位。</param>
    /// <param name="sign">是否强制正指数符号。</param>
    [Theory]
    [InlineData("0.00E+00", 1, 1, 2, 2, 2, true)]
    [InlineData("0.0E-0", 1, 1, 1, 1, 1, false)]
    [InlineData("0E0", 1, 1, 0, 0, 1, false)]
    [InlineData("##0.0E+0", 3, 1, 1, 1, 1, true)]
    [InlineData("00.00E+000", 2, 2, 2, 2, 3, true)]
    [InlineData("#,##0.0E+00", 4, 1, 1, 1, 2, true)]
    [InlineData("#.##E+0", 1, 0, 2, 0, 1, true)]
    [InlineData("0.0##E+0", 1, 1, 3, 1, 1, true)]
    public async Task ScientificFieldsAreNative(string code, int interval, int integer, int decimals, int minimum, int exponent, bool sign)
    {
        XDocument document = await ExportAsync(code, 12200000); XElement root = Root(document), native = Assert.Single(root.Elements(Number + "scientific-number"));
        Assert.Equal(Number + "number-style", root.Name); Assert.Null(root.Element(Number + "number"));
        Assert.Equal(interval.ToString(CultureInfo.InvariantCulture), native.Attribute(Number + "exponent-interval")?.Value);
        Assert.Equal(integer.ToString(CultureInfo.InvariantCulture), native.Attribute(Number + "min-integer-digits")?.Value);
        Assert.Equal(decimals.ToString(CultureInfo.InvariantCulture), native.Attribute(Number + "decimal-places")?.Value);
        Assert.Equal(minimum, (int?)native.Attribute(Number + "min-decimal-places") ?? decimals);
        Assert.Equal(exponent.ToString(CultureInfo.InvariantCulture), native.Attribute(Number + "min-exponent-digits")?.Value);
        Assert.Equal(sign ? "true" : "false", native.Attribute(Number + "forced-exponent-sign")?.Value);
        Assert.Equal(code.Contains(',') ? "true" : "false", native.Attribute(Number + "grouping")?.Value);
        Assert.Null(native.Attribute(Number + "display-factor")); Assert.Equal("12200000", Cell(document).Attribute(Office + "value")?.Value);
    }

    /// <summary>按独立的科学/工程数学定义解释实际XML，覆盖官方示例、负小数、零和舍入进位；不是Office渲染器。</summary>
    /// <param name="code">输入格式。</param>
    /// <param name="value">原始数值。</param>
    /// <param name="expected">事先确定的显示结果。</param>
    [Theory]
    [InlineData("0.00E+00", 12200000, "1.22E+07")]
    [InlineData("#0.0E+0", 12200000, "12.2E+6")]
    [InlineData("##0.00E+0", 12345, "12.35E+3")]
    [InlineData("0.00E+00", -0.0123, "-1.23E-02")]
    [InlineData("0.00E+00", 0, "0.00E+00")]
    [InlineData("0.00E+00", 9.999, "1.00E+01")]
    public async Task DeclaredScientificRulesMatchKnownExamples(string code, double value, string expected)
    {
        XDocument document = await ExportAsync(code, value); Assert.Equal(expected, Probe(Root(document).Element(Number + "scientific-number")!, value));
    }

    /// <summary>极小/极大和负float保持不变，格式转换不能预先计算并溢出、取绝对值或改写数据。</summary>
    /// <param name="value">IEEE原始有限数值。</param>
    [Theory]
    [InlineData(double.Epsilon)] [InlineData(double.MaxValue)] [InlineData(double.MinValue)] [InlineData(-1e-200)]
    public async Task ScientificFormattingKeepsExtremeRawValues(double value)
    {
        XElement cell = Cell(await ExportAsync("0.00E+000", value));
        Assert.Equal("float", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), cell.Attribute(Office + "value")?.Value);
        Assert.Equal("准备显示", cell.Element(Text + "p")?.Value); Assert.Null(cell.Attribute(Table + "formula"));
    }

    /// <summary>区域、颜色、引号和转义E均为独立语义，不把引号里的E误识别为指数。</summary>
    [Fact]
    public async Task LocaleColorAndLiteralsSurroundScientificNumber()
    {
        XElement root = Root(await ExportAsync("[Red][$-407]\"E<\"0.00E+00\\E", 12.3));
        Assert.Equal("de-DE", OdsPackageTestReader.CultureName(root));
        Assert.Equal(new[] { "E<", "E" }, root.Elements(Number + "text").Select(element => element.Value));
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("#FF0000", root.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value);
    }

    /// <summary>科学和普通数字同属number-style，可在条件段互相映射，目标不能引用自身或变成百分比根。</summary>
    [Fact]
    public async Task ScientificAndDecimalSectionsKeepEditableConditionMap()
    {
        XDocument document = await ExportAsync("[>=1000]0.00E+00;[Red][<0]0.0E-0;0.00", -1234);
        XElement root = Root(document); Assert.NotNull(root.Element(Number + "number"));
        Assert.Equal(new[] { "value()>=1000", "value()<0" }, root.Elements(Style + "map").Select(map => map.Attribute(Style + "condition")!.Value));
        foreach (XElement map in root.Elements(Style + "map"))
        {
            XElement target = Named(document, map.Attribute(Style + "apply-style-name")!.Value);
            Assert.NotSame(root, target); Assert.Equal(root.Name, target.Name); Assert.Equal("true", target.Attribute(Style + "volatile")?.Value);
            Assert.NotNull(target.Element(Number + "scientific-number"));
        }
    }

    /// <summary>非法或当前不能无损表达的指数语法应在写包前拒绝，不能把尾部符号当作文字蒙混。</summary>
    /// <param name="code">不支持/畸形代码。</param>
    [Theory]
    [InlineData("0.0E+")] [InlineData("0.0E+0.0")] [InlineData("0.0E++00")] [InlineData("0.0E+##")]
    [InlineData("0.0E+0E+0")] [InlineData("0.0E+00%")]
    [InlineData("0.0,E+00")] [InlineData("0.0E+00,")]
    [InlineData("0.0e+00")] [InlineData("0.0E+00;0.0E+")]
    public async Task InvalidOrUnrepresentableScientificCodeIsRejected(string code)
        => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code, 1));

    /// <summary>正式准备配置原生.NET科学显示并指定Excel科学码；流出口保持原值及已有准备快照。</summary>
    [Fact]
    public async Task FormalPrepareAndStreamExportKeepScientificCode()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"parameters":[{"name":"Amount"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","name":"Amount","width":100,"height":10,"expression":"[Parameters.Amount]","valueFormat":{"kind":"Custom","format":"E2"},"formatString":"0.00E+00"}]}]}]}
            """, "science.json");
        report.SetParameter("Amount", 12200000); await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument document = Read(output.ToArray());
        Assert.Equal("12200000", Cell(document).Attribute(Office + "value")?.Value); Assert.NotNull(Root(document).Element(Number + "scientific-number")); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>表格和文字复用同一科学数据样式，导出后各格原值保持，不另建表格专用解析器。</summary>
    [Fact]
    public async Task TableAndTextShareScientificDefinition()
    {
        const string code = "##0.00E+00";
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 120, Height = 100, Bands = [new() { Components = [
            new() { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 80, 8), FormatString = code, Content = new TextLayoutContent { Text = "文字", NumericValue = 12345 } },
            new() { ComponentKind = nameof(TableObject), Bounds = new(0, 8, 80, 8), Content = new TableLayoutContent { ColumnWidths = [80], Rows = [new() { Height = 8,
                Cells = [new() { Text = "表格", NumericValue = -0.123, FormatString = code }] }] } }
        ] }] }] };
        XDocument document = Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        XElement[] cells = document.Descendants(Table + "table-cell").Where(element => element.Attribute(Office + "value-type") is not null).ToArray();
        Assert.Equal(new[] { "12345", "-0.123" }, cells.Select(element => element.Attribute(Office + "value")?.Value));
        Assert.Single(document.Descendants(Number + "scientific-number"));
        Assert.Single(cells.Select(element => Named(document, element.Attribute(Table + "style-name")!.Value).Attribute(Style + "data-style-name")!.Value).Distinct());
    }

    /// <summary>科学格式后段无效时正式FPX文件出口保留旧文件，不能先写入成功前段再报错。</summary>
    [Fact]
    public async Task InvalidScientificTailPreservesFormalFile()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 120, Height = 100, Bands = [new() { Components = [new()
        { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 100, 8), FormatString = "0.00E+00;0.0E+", Content = new TextLayoutContent { Text = "保留", NumericValue = 1 } }] }] }] };
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, layout, "科学无效后段"); prepared.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(prepared);
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-scientific-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old"); await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, path));
            Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>解释固定小数的原生科学属性以核对规范例值，不重用产品解析器，也不解释其他ODF绘图/区域语法。</summary>
    private static string Probe(XElement native, double value)
    {
        int interval = (int)native.Attribute(Number + "exponent-interval")!, decimals = (int)native.Attribute(Number + "decimal-places")!;
        int exponent = value == 0 ? 0 : (int)(Math.Floor(Math.Log10(Math.Abs(value)) / interval) * interval);
        double mantissa = value / Math.Pow(10, exponent); mantissa = Math.Round(mantissa, decimals, MidpointRounding.AwayFromZero);
        if (Math.Abs(mantissa) >= Math.Pow(10, interval)) { mantissa /= Math.Pow(10, interval); exponent += interval; }
        string sign = exponent < 0 ? "-" : (bool)native.Attribute(Number + "forced-exponent-sign")! ? "+" : "";
        return mantissa.ToString("F" + decimals, CultureInfo.InvariantCulture) + "E" + sign
            + Math.Abs(exponent).ToString("D" + (int)native.Attribute(Number + "min-exponent-digits")!, CultureInfo.InvariantCulture);
    }

    /// <summary>读取实际单元格的默认数据样式。</summary>
    private static XElement Root(XDocument document) => Named(document, Named(document, Cell(document).Attribute(Table + "style-name")!.Value).Attribute(Style + "data-style-name")!.Value);
    /// <summary>按唯一名称查找定义，重复名称必须使断言失败。</summary>
    private static XElement Named(XDocument document, string name) => document.Descendants().Single(element => element.Attribute(Style + "name")?.Value == name);
    /// <summary>取得唯一有类型业务值的锚点。</summary>
    private static XElement Cell(XDocument document) => document.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);
    /// <summary>读取真实压缩包内容。</summary>
    private static XDocument Read(byte[] bytes) => OdsPackageTestReader.Read(bytes);
    /// <summary>合成准备布局，明确分开原值/准备文字和Excel样式。</summary>
    private static async Task<XDocument> ExportAsync(string code, double value)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 120, Height = 100, Bands = [new() { Components = [new()
        { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 100, 8), FormatString = code, Content = new TextLayoutContent { Text = "准备显示", NumericValue = value } }] }] }] };
        return Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
    }
}

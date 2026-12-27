using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>核对ODF 1.3分数原生占位、固定/可变分母及明确拒绝边界，不以准备文字替代原值。</summary>
public sealed class OdsFractionFormatTests
{
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>字段可按Calc导入规则独立还原；?保持空位对齐，不偷换为0或#。</summary>
    /// <param name="code">规范分数掩码。</param>
    /// <param name="integer">整数最少位数；-1表示不带整数部分。</param>
    /// <param name="numerator">分子?占位数量。</param>
    /// <param name="denominator">固定分母或可变分母上界。</param>
    /// <param name="fixedDenominator">是否固定分母。</param>
    [Theory]
    [InlineData("# ?/?", 0, 1, 9, false)]
    [InlineData("# ??/??", 0, 2, 99, false)]
    [InlineData("# ???/???", 0, 3, 999, false)]
    [InlineData("0 ?/?", 1, 1, 9, false)]
    [InlineData("000 ?/??", 3, 1, 99, false)]
    [InlineData("#,##0 ?/?", 1, 1, 9, false)]
    [InlineData("# ?/8", 0, 1, 8, true)]
    [InlineData("# ??/16", 0, 2, 16, true)]
    [InlineData("?/?", -1, 1, 9, false)]
    [InlineData("??/??", -1, 2, 99, false)]
    [InlineData("?/8", -1, 1, 8, true)]
    [InlineData("# ?/2147483647", 0, 1, 2147483647, true)]
    [InlineData("# ?/?????????", 0, 1, 999999999, false)]
    public async Task NativeFractionPreservesMask(string code, int integer, int numerator, int denominator, bool fixedDenominator)
    {
        XDocument package = await ExportAsync(code); XElement fraction = Assert.Single(package.Descendants(Number + "fraction"));
        Assert.Equal(integer < 0 ? null : integer.ToString(CultureInfo.InvariantCulture), fraction.Attribute(Number + "min-integer-digits")?.Value);
        Assert.Equal(numerator.ToString(CultureInfo.InvariantCulture), fraction.Attribute(Number + "min-numerator-digits")?.Value);
        Assert.Equal(denominator.ToString(CultureInfo.InvariantCulture), fraction.Attribute(Number + (fixedDenominator ? "denominator-value" : "max-denominator-value"))?.Value);
        Assert.Equal(fixedDenominator ? null : code[(code.IndexOf('/') + 1)..].Length.ToString(CultureInfo.InvariantCulture), fraction.Attribute(Number + "min-denominator-digits")?.Value);
        Assert.Equal(code.Contains(',') ? "true" : "false", fraction.Attribute(Number + "grouping")?.Value);
        Assert.Equal(Number + "number-style", fraction.Parent!.Name); Assert.Equal(Office + "styles", fraction.Parent.Parent!.Name);
        Assert.Empty(fraction.Elements()); Assert.DoesNotContain(fraction.Attributes(), attribute => attribute.Name.LocalName.StartsWith("zeros-", StringComparison.Ordinal));
        XElement cell = package.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);
        Assert.Equal("float", cell.Attribute(Office + "value-type")?.Value); Assert.Equal("1.25", cell.Attribute(Office + "value")?.Value);
        Assert.Equal("原准备显示", cell.Element(Text + "p")?.Value); Assert.Null(cell.Attribute(Table + "formula"));
    }

    /// <summary>分数继续参与原有多段、颜色区域、混合百分比和第四文字段，不另建条件规划。</summary>
    [Theory]
    [InlineData("# ?/?;(# ?/?)")]
    [InlineData("[Red][$-409]# ?/8;[$-407](# ??/16);\"zero\"")]
    [InlineData("[>100]# ?/?;0.00")]
    [InlineData("# ?/?;0.0%;\"zero\";\"ID:\"@")]
    public async Task FractionsComposeWithExistingSections(string code)
    {
        XDocument package = await ExportAsync(code); Assert.NotEmpty(package.Descendants(Number + "fraction"));
        foreach (XElement map in package.Descendants(Style + "map"))
        {
            XElement target = package.Descendants().Single(element => element.Attribute(Style + "name")?.Value == map.Attribute(Style + "apply-style-name")!.Value);
            Assert.Equal(Office + "styles", target.Parent!.Name); Assert.Equal(map.Parent!.Name, target.Name);
        }
    }

    /// <summary>ODF 1.3无法忠实表示的补零/可选分子、特殊分隔和越界值继续显式拒绝。</summary>
    /// <param name="code">不支持或畸形代码。</param>
    [Theory]
    [InlineData("# 0/0")] [InlineData("# #?/??")] [InlineData("# ?/00")] [InlineData("# ?/08")]
    [InlineData("# ?/0")] [InlineData("# ?/2147483648")] [InlineData("# ?/??????????")]
    [InlineData("#  ?/?")] [InlineData("#\"-\"?/?")] [InlineData("# ?/?%")]
    [InlineData("# ?/?E+00")] [InlineData("#,, ?/?")] [InlineData("# ?/? ?/?")]
    [InlineData("# ?/2?")] [InlineData("# ?/-8")] [InlineData("# ?/8.0")]
    [InlineData("# ?/8,")] [InlineData("# ?/?,")]
    public async Task UnsupportedFractionNeverPartiallyExports(string code) => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code));

    /// <summary>引用/转义斜杠仍为普通字面量，不能被新分数解析器抢占。</summary>
    [Theory]
    [InlineData("0\"/\"")] [InlineData("0\\/")]
    public async Task LiteralSlashRemainsOrdinaryNumber(string code)
    {
        XDocument package = await ExportAsync(code); Assert.Empty(package.Descendants(Number + "fraction")); Assert.NotEmpty(package.Descendants(Number + "number"));
    }

    /// <summary>正式FPX和Report流入口保存格式及原始负数，不重写准备快照。</summary>
    [Fact]
    public async Task FormalPreparedExportRetainsFraction()
    {
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, Layout("# ?/8;(# ?/8)", -1.25), "分数"); prepared.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(prepared); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); Assert.Same(snapshot, report.PreparedPages);
        XDocument package = OdsPackageTestReader.Read(output.ToArray()); Assert.NotEmpty(package.Descendants(Number + "fraction"));
        Assert.Equal("-1.25", package.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null).Attribute(Office + "value")?.Value);
    }

    /// <summary>构造单格原值与独立准备文字。</summary>
    private static ReportLayoutDocument Layout(string code, double value = 1.25) => new() { Pages = [new() { Width = 140, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 100, 8), FormatString = code, Content = new TextLayoutContent { Text = "原准备显示", NumericValue = value } }] }] }] };
    /// <summary>实际导出原生包后保留两部件作用域查询。</summary>
    private static async Task<XDocument> ExportAsync(string code) => OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code) })).Content);
}

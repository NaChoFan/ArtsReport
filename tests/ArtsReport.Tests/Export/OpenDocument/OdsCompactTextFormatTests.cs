using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>独立及末尾省写文字格式复用原生类型条件，数值不能变成字符串或被文字前后缀改写。</summary>
public sealed class OdsCompactTextFormatTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>独立文字段使用真正text-content；当前原值和准备文字均不因格式改变。</summary>
    /// <param name="code">含真实@的独立或末尾文字段。</param>
    /// <param name="value">原始文字。</param>
    /// <param name="display">按原生占位独立读回的显示。</param>
    [Theory]
    [InlineData("@", "0012", "0012")]
    [InlineData("\"ID:\"@", "0012", "ID:0012")]
    [InlineData("\"ID:\"@", "=1+2", "ID:=1+2")]
    [InlineData("@\"/\"@", "汉<&>😀", "汉<&>😀/汉<&>😀")]
    [InlineData("\\@@\\@", "0012", "@0012@")]
    [InlineData("\"A;B\"@", "0012", "A;B0012")]
    [InlineData("0.00;\"ID:\"@", "0012", "ID:0012")]
    [InlineData("0.00;(0.00);\"ID:\"@", "0012", "ID:0012")]
    [InlineData(";@", "0012", "0012")]
    public async Task RealTextTokenPreservesNativeText(string code, string value, string display)
    {
        XDocument package = await ExportAsync(code, new() { Text = value }); XElement cell = Cell(package), data = TextData(package);
        Assert.Equal("string", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(value, cell.Element(Text + "p")?.Value); Assert.Null(cell.Attribute(Table + "formula"));
        Assert.Equal(Number + "text-style", data.Name); Assert.Equal(Office + "styles", data.Parent!.Name);
        Assert.Equal(display, string.Concat(data.Elements().Where(element => element.Name.Namespace == Number).Select(element => element.Name == Number + "text-content" ? value : element.Value)));
    }

    /// <summary>独立文字代码不对数值附加文字、颜色或精度；默认数字为General，随当前类型保留可编辑文字分支。</summary>
    /// <param name="code">独立文字代码。</param>
    /// <param name="value">原始数值。</param>
    [Theory]
    [InlineData("@", 0)] [InlineData("@", -1.25)] [InlineData("\"ID:\"@", 12.5)]
    [InlineData("[Red][$-409]\"ID:\"@", -1.25)] [InlineData("@", double.MaxValue)] [InlineData("@", double.Epsilon)]
    public async Task StandaloneTextKeepsNumericGeneral(string code, double value)
    {
        XDocument package = await ExportAsync(code, new() { Text = "原准备显示", NumericValue = value }); XElement source = CellStyle(package), numeric = Named(package, source.Attribute(Style + "data-style-name")!.Value);
        Assert.Equal(Number + "number-style", numeric.Name); Assert.Empty(numeric.Element(Number + "number")!.Attributes());
        Assert.Null(numeric.Element(Style + "text-properties")); Assert.Empty(numeric.Elements(Number + "text")); Assert.Empty(numeric.Elements(Style + "map"));
        Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), Cell(package).Attribute(Office + "value")?.Value);
        Assert.Equal("原准备显示", Cell(package).Element(Text + "p")?.Value); Assert.NotNull(TextData(package));
    }

    /// <summary>省写前一/二数字段分别等同完整数值规则，尤其保留负号角色和零分支；不是补空段隐藏数字。</summary>
    /// <param name="compact">文字末尾省写代码。</param>
    /// <param name="expanded">数字部分的原有等价代码。</param>
    /// <param name="value">当前正负零值。</param>
    [Theory]
    [InlineData("0.00;@", "0.00", 1.25)] [InlineData("0.00;@", "0.00", -1.25)] [InlineData("0.00;@", "0.00", 0)]
    [InlineData("0.00;(0.00);@", "0.00;(0.00)", -1.25)] [InlineData("0.00;(0.00);@", "0.00;(0.00)", 0)]
    [InlineData("0.0%;(0.00);@", "0.0%;(0.00)", -0.125)] [InlineData("# ?/?;@", "# ?/?", -1.25)]
    [InlineData("0.00E+00;@", "0.00E+00", 1250)] [InlineData(";@", "\"\"", 0)]
    public async Task CompactNumericPartMatchesExistingPlan(string compact, string expanded, double value)
    {
        var input = new TextLayoutContent { Text = "原", NumericValue = value };
        XDocument left = await ExportAsync(compact, input), right = await ExportAsync(expanded, input);
        Assert.Equal(NumericSignature(left), NumericSignature(right)); Assert.Equal("float", Cell(left).Attribute(Office + "value-type")?.Value);
        Assert.Equal("原", Cell(left).Element(Text + "p")?.Value); Assert.NotNull(TextData(left));
    }

    /// <summary>文字颜色区域只作用于文字分支；独立数字General仍继承明确区域而不继承文字颜色。</summary>
    [Fact]
    public async Task StandaloneLocaleAndColorAreKeptInTheirRoles()
    {
        XDocument package = await ExportAsync("[Red][$-407]\"ID:\"@", new() { Text = "0012" });
        XElement text = TextData(package), numeric = Named(package, CellStyle(package).Attribute(Style + "data-style-name")!.Value);
        Assert.Equal("de-DE", OdsPackageTestReader.CultureName(text)); Assert.Equal("de-DE", OdsPackageTestReader.CultureName(numeric));
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("#FF0000", text.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value); Assert.Null(numeric.Element(Style + "text-properties"));
    }

    /// <summary>没有真实@的引用或转义仍是原数字字面量；不能用string.Contains误判文字段。</summary>
    /// <param name="code">只有字面@的格式。</param>
    [Theory]
    [InlineData("\"@\"")] [InlineData("\\@")] [InlineData("0.00;\"@\"")] [InlineData("0.00;\\@")]
    public async Task QuotedAtDoesNotBecomeTextSection(string code)
    {
        XDocument package = await ExportAsync(code, new() { Text = "原", NumericValue = -1 });
        Assert.Empty(package.Descendants(Number + "text-style")); Assert.DoesNotContain(CellStyle(package).Elements(Style + "map"), element => element.Attribute(Style + "condition")!.Value.Contains("ISTEXT", StringComparison.Ordinal));
    }

    /// <summary>仍未核实的非末尾文字、数字文字混用及非法条件/首部/指令均完整拒绝。</summary>
    /// <param name="code">非法或未支持格式。</param>
    [Theory]
    [InlineData("@;0.00")] [InlineData("0;@;0")] [InlineData("0.00;@0")] [InlineData("0.00;[>0]@")]
    [InlineData("[Unknown]@")] [InlineData("[Red][Blue]@")] [InlineData("@\\")] [InlineData("@;@")]
    [InlineData("0;0;0;@;@")] [InlineData("0.00;*_@")] [InlineData("0.00;\"broken")]
    public async Task UnknownTextPlacementCannotPartiallyPass(string code) => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code, new() { Text = "保留" }));

    /// <summary>正式Prepare/Report流入口支持独立文字代码，数据授权不写入保存快照。</summary>
    [Fact]
    public async Task FormalPrepareKeepsStandaloneTextAndSnapshot()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"parameters":[{"name":"Code"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","width":100,"height":10,"expression":"[Parameters.Code]","formatString":"\"ID:\"@"}]}]}]}
            """, "compact-text.json"); report.SetParameter("Code", "0012"); await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument package = OdsPackageTestReader.Read(output.ToArray());
        Assert.Equal("0012", Cell(package).Element(Text + "p")?.Value); Assert.NotNull(TextData(package)); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>将实际数据定义及映射递归还原为去名称的结构，跨包不能靠样式编号巧合比较。</summary>
    private static string NumericSignature(XDocument package)
    {
        XElement cell = CellStyle(package);
        string Read(XElement data) => data.Name.LocalName + "[" + string.Join(',', data.Attributes().Where(attribute => attribute.Name != Style + "name" && attribute.Name != Style + "volatile").Select(attribute => attribute.Name + "=" + attribute.Value)) + "]"
            + string.Concat(data.Elements().Select(element => element.Name == Style + "map" ? "map(" + element.Attribute(Style + "condition")!.Value + ":" + Read(Named(package, element.Attribute(Style + "apply-style-name")!.Value)) + ")" : element.ToString(SaveOptions.DisableFormatting)));
        return Read(Named(package, cell.Attribute(Style + "data-style-name")!.Value)) + string.Concat(cell.Elements(Style + "map").Where(map => !map.Attribute(Style + "condition")!.Value.Contains("ISTEXT", StringComparison.Ordinal))
            .Select(map => map.Attribute(Style + "condition")!.Value + Read(Named(package, Named(package, map.Attribute(Style + "apply-style-name")!.Value).Attribute(Style + "data-style-name")!.Value))));
    }
    /// <summary>按唯一名称查找真实跨部件定义。</summary>
    private static XElement Named(XDocument package, string name) => package.Descendants().Single(element => element.Attribute(Style + "name")?.Value == name);
    /// <summary>取得唯一有类型业务格。</summary>
    private static XElement Cell(XDocument package) => package.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);
    /// <summary>取得业务格默认样式。</summary>
    private static XElement CellStyle(XDocument package) => Named(package, Cell(package).Attribute(Table + "style-name")!.Value);
    /// <summary>文字类型映射优先，目标公共同族且无递归。</summary>
    private static XElement TextData(XDocument package)
    {
        XElement map = CellStyle(package).Elements(Style + "map").First(); Assert.Equal("of:is-true-formula(ISTEXT([.A1]))", map.Attribute(Style + "condition")?.Value);
        XElement target = Named(package, map.Attribute(Style + "apply-style-name")!.Value); Assert.Equal(Office + "styles", target.Parent!.Name); Assert.Equal("table-cell", target.Attribute(Style + "family")?.Value); Assert.Empty(target.Elements(Style + "map"));
        return Named(package, target.Attribute(Style + "data-style-name")!.Value);
    }
    /// <summary>实际包入口；数值与准备显示分离。</summary>
    private static async Task<XDocument> ExportAsync(string code, TextLayoutContent value) => OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = new()
        { Pages = [new() { Width = 140, Height = 100, Bands = [new() { Components = [new() { ComponentKind = nameof(TextObject), Bounds = new(0,0,100,8), FormatString = code, Content = value }] }] }] } })).Content);
}

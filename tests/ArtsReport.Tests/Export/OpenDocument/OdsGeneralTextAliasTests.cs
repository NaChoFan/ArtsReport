using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>文字上下文的General是内容别名；普通General及其负段不能被误判为末尾文字。</summary>
public sealed class OdsGeneralTextAliasTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private const string Numeric = "0.00;(0.00);\"zero\";";

    /// <summary>别名、重复内容、引用和转义均以原生节点保存，不能先拼接到原始文字。</summary>
    /// <param name="tail">第四文字段。</param>
    /// <param name="expected">按原生内容占位读回的显示。</param>
    [Theory]
    [InlineData("General", "0012")] [InlineData("general", "0012")] [InlineData("gEnErAl", "0012")]
    [InlineData("\"ID:\"General", "ID:0012")]
    [InlineData("General\"/\"General", "0012/0012")]
    [InlineData("General@", "00120012")]
    [InlineData("\\@General\\@", "@0012@")]
    [InlineData("\"General\"General", "General0012")]
    [InlineData("General\"General\"", "0012General")]
    public async Task FourthGeneralAliasIsNativeText(string tail, string expected)
    {
        XDocument package = await ExportAsync(Numeric + tail, new() { Text = "0012" }); XElement data = TextData(package);
        Assert.Equal(expected, ReadText(data, "0012")); Assert.NotEmpty(data.Elements(Number + "text-content"));
        Assert.Equal("0012", Cell(package).Element(Text + "p")?.Value); Assert.Equal("string", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Null(Cell(package).Attribute(Table + "formula"));
    }

    /// <summary>已有真实@确定文字上下文时可组合General，省写一/二数字段不受影响。</summary>
    /// <param name="code">明确文字的独立或末尾省写代码。</param>
    [Theory]
    [InlineData("General@")] [InlineData("@General")] [InlineData("0.00;General@")]
    [InlineData("0.00;(0.00);@General")]
    public async Task RealAtEstablishesCompactTextContext(string code)
    {
        XDocument package = await ExportAsync(code, new() { Text = "=1+2" });
        Assert.Equal("=1+2=1+2", ReadText(TextData(package), "=1+2")); Assert.Equal("=1+2", Cell(package).Element(Text + "p")?.Value);
        Assert.Equal("string", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Null(Cell(package).Attribute(Table + "formula"));
    }

    /// <summary>增加别名后不能让普通General突然多出文字类型映射，亦不能丢失其数字条件。</summary>
    /// <param name="code">已有合法数字General代码。</param>
    [Theory]
    [InlineData("General")] [InlineData("general")] [InlineData("0.00;General")]
    [InlineData("General;(0.00)")] [InlineData("[Red][$-407]General")]
    public async Task NumericGeneralKeepsItsExistingRole(string code)
    {
        XDocument package = await ExportAsync(code, new() { Text = "原准备值", NumericValue = -12.5 });
        Assert.Empty(package.Descendants(Number + "text-style"));
        Assert.DoesNotContain(package.Descendants(Style + "map"), map => map.Attribute(Style + "condition")!.Value.Contains("ISTEXT", StringComparison.Ordinal));
        Assert.Equal("float", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Equal("-12.5", Cell(package).Attribute(Office + "value")?.Value);
        if (code.Contains(';')) Assert.Contains(package.Descendants(Style + "map"), map => map.Attribute(Style + "condition")?.Value == "value()>=0");
    }

    /// <summary>当前是数字也保留文字编辑分支；原数值、准备正文和前三数值段维持原状。</summary>
    /// <param name="value">正负零或极值。</param>
    [Theory]
    [InlineData(12.5)] [InlineData(-12.5)] [InlineData(0)] [InlineData(double.Epsilon)] [InlineData(double.MaxValue)]
    public async Task NumericValuesAreNotStringifiedByTextAlias(double value)
    {
        XDocument package = await ExportAsync(Numeric + "\"ID:\"General", new() { Text = "原准备值", NumericValue = value });
        Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), Cell(package).Attribute(Office + "value")?.Value);
        Assert.Equal("float", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Equal("原准备值", Cell(package).Element(Text + "p")?.Value);
        Assert.Equal("ID:0012", ReadText(TextData(package), "0012"));
        Assert.Equal(new[] { "value()>0", "value()<0" }, package.Descendants().Single(element => element.Name.Namespace == Number && element.Elements(Style + "map").Any()).Elements(Style + "map").Select(map => map.Attribute(Style + "condition")!.Value));
    }

    /// <summary>区域和颜色属于真正文字数据定义，未引用General不是输出字面词。</summary>
    [Fact]
    public async Task LocaleAndColorStayOnTextDefinition()
    {
        XDocument package = await ExportAsync(Numeric + "[Red][$-407]\"ID:\"General", new() { Text = "0012" }); XElement text = TextData(package);
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("de-DE", OdsPackageTestReader.CultureName(text)); Assert.Equal("#FF0000", text.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value);
        Assert.DoesNotContain(text.Elements(Number + "text"), element => element.Value.Contains("General", StringComparison.Ordinal));
    }

    /// <summary>更长单词、数字混入、无真实@的未知省写和非末尾文字仍完整拒绝。</summary>
    /// <param name="code">非法或未支持的完整代码。</param>
    [Theory]
    [InlineData(Numeric + "Generally")] [InlineData(Numeric + "General0")]
    [InlineData(Numeric + "[>0]General")] [InlineData(Numeric + "[Unknown]General")]
    [InlineData(Numeric + "General\\")] [InlineData("0.00;\"ID:\"General")]
    [InlineData("General@;0.00")] [InlineData("0;General@;0")]
    public async Task AliasCannotMakeUnknownCodePartiallyPass(string code) => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code, new() { Text = "保留" }));

    /// <summary>实际FPX/Report流入口保留别名、原始文字及准备快照。</summary>
    [Fact]
    public async Task FormalPreparedExportSupportsAlias()
    {
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, Layout(Numeric + "General", new() { Text = "0012" }), "文字General"); prepared.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(prepared); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument package = OdsPackageTestReader.Read(output.ToArray());
        Assert.Equal("0012", ReadText(TextData(package), "0012")); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>只解释原生文字/内容节点，不依赖产品解析函数。</summary>
    private static string ReadText(XElement data, string text) => string.Concat(data.Elements().Where(element => element.Name.Namespace == Number).Select(element => element.Name == Number + "text-content" ? text : element.Value));
    /// <summary>按真实名称和父级查到公共同族文字目标。</summary>
    private static XElement TextData(XDocument package)
    {
        XElement source = Named(package, Cell(package).Attribute(Table + "style-name")!.Value), map = source.Elements(Style + "map").First();
        Assert.Equal("of:is-true-formula(ISTEXT([.A1]))", map.Attribute(Style + "condition")?.Value);
        XElement target = Named(package, map.Attribute(Style + "apply-style-name")!.Value); Assert.Equal(Office + "styles", target.Parent!.Name); Assert.Equal("table-cell", target.Attribute(Style + "family")?.Value); Assert.Empty(target.Elements(Style + "map"));
        XElement data = Named(package, target.Attribute(Style + "data-style-name")!.Value); Assert.Equal(Number + "text-style", data.Name); Assert.Equal(Office + "styles", data.Parent!.Name); return data;
    }
    /// <summary>解析真实跨部件唯一名称。</summary>
    private static XElement Named(XDocument package, string name) => package.Descendants().Single(element => element.Attribute(Style + "name")?.Value == name);
    /// <summary>取得有类型业务格。</summary>
    private static XElement Cell(XDocument package) => package.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);
    /// <summary>构造独立准备布局。</summary>
    private static ReportLayoutDocument Layout(string code, TextLayoutContent value) => new() { Pages = [new() { Width = 140, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), Bounds = new(0,0,100,8), FormatString = code, Content = value }] }] }] };
    /// <summary>实际原生包出口。</summary>
    private static async Task<XDocument> ExportAsync(string code, TextLayoutContent value) => OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code,value) })).Content);
}

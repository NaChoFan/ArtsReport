using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>直接检查两个实际XML部件的作用域与区域属性，覆盖RNG不能证明的ODF正文约束。</summary>
public sealed class OdsStyleConformanceTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    /// <summary>19.466禁止条件目标为自动样式；同类数据定义须在styles.xml公共样式中解析，不能留在content自动区。</summary>
    /// <param name="code">含隐式或显式映射的真实格式。</param>
    [Theory]
    [InlineData("0.00;(0.00)")] [InlineData("[>100]0.0;[<0]0.00;0.000")]
    [InlineData("[>=.1]0.0%;0.00%")] [InlineData("[>=1000]0.00E+00;0.00")]
    public async Task DataMapTargetsResolveInCommonStyles(string code)
    {
        XDocument package = await ExportAsync(code); XElement common = Common(package);
        Assert.Empty(Content(package).Descendants().Where(element => element.Name.Namespace == Number));
        Assert.NotEmpty(common.Elements());
        foreach (XElement map in package.Descendants(Style + "map"))
        {
            XElement target = package.Descendants().Single(element => element.Attribute(Style + "name")?.Value == map.Attribute(Style + "apply-style-name")?.Value);
            Assert.Same(common, target.Parent); Assert.Equal(map.Parent!.Name, target.Name); Assert.NotSame(map.Parent, target);
            Assert.Equal("true", target.Attribute(Style + "volatile")?.Value);
        }
        foreach (XAttribute reference in Content(package).Descendants().Attributes(Style + "data-style-name"))
            Assert.Single(common.Elements().Where(element => element.Attribute(Style + "name")?.Value == reference.Value));
    }

    /// <summary>19.360能用language/country表达的具体区域不能再写冗余RFC标签，日期/时间/数字入口一致。</summary>
    /// <param name="code">Excel区域及数据格式。</param>
    /// <param name="language">ISO语言。</param>
    /// <param name="country">ISO区域。</param>
    [Theory]
    [InlineData("[$-409]0.00", "en", "US")]
    [InlineData("[$-407]yyyy-mm-dd", "de", "DE")]
    [InlineData("[$-40C]hh:mm:ss", "fr", "FR")]
    [InlineData("[$-409]0.0%", "en", "US")]
    public async Task SimpleLocaleUsesLanguageAndCountryWithoutRfc(string code, string language, string country)
    {
        XDocument package = await ExportAsync(code);
        XElement data = Assert.Single(package.Descendants().Where(element => element.Name.Namespace == Number && element.Name.LocalName.EndsWith("-style", StringComparison.Ordinal)));
        Assert.Equal(language, data.Attribute(Number + "language")?.Value); Assert.Equal(country, data.Attribute(Number + "country")?.Value);
        Assert.Null(data.Attribute(Number + "rfc-language-tag"));
    }

    /// <summary>带显式文字体系的LCID不能降为简单语言地区；完整RFC与script保留，兼容属性不得矛盾。</summary>
    /// <param name="name">运行时已知的具体区域。</param>
    [Theory]
    [InlineData("sr-Latn-RS")] [InlineData("uz-Cyrl-UZ")]
    public async Task ScriptSpecificLocaleRemainsExplicit(string name)
    {
        CultureInfo culture = CultureInfo.GetCultureInfo(name); string code = "[$-" + culture.LCID.ToString("X", CultureInfo.InvariantCulture) + "]0.00";
        XDocument package = await ExportAsync(code); XElement data = Assert.Single(package.Descendants(Number + "number-style"));
        Assert.Equal(culture.Name, data.Attribute(Number + "rfc-language-tag")?.Value);
        Assert.Equal(culture.Name.Split('-')[1], data.Attribute(Number + "script")?.Value);
        Assert.Equal(culture.TwoLetterISOLanguageName, data.Attribute(Number + "language")?.Value);
        Assert.Equal(new RegionInfo(culture.Name).TwoLetterISORegionName, data.Attribute(Number + "country")?.Value);
    }

    /// <summary>跨页共享公共数据定义，单元格/行列物理样式与各表纸张仍按原职责保存。</summary>
    [Fact]
    public async Task TwoSheetsShareCommonDataAndKeepAutomaticCellAndPageStyles()
    {
        ReportLayoutDocument layout = Layout("[$-407]0.00;(0.00)"); layout.Pages.Add(Layout("[$-407]0.00;(0.00)").Pages[0]);
        XDocument package = OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        XElement common = Common(package); Assert.Equal(2, common.Elements(Number + "number-style").Count());
        Assert.Equal(2, Content(package).Descendants(Table + "table").Count());
        Assert.NotEmpty(Content(package).Descendants(Style + "table-cell-properties")); Assert.NotEmpty(Content(package).Descendants(Style + "table-row-properties"));
        Assert.Equal(2, package.Descendants(Style + "page-layout").Count()); Assert.Equal(2, package.Descendants(Style + "master-page").Count());
        string[] names = package.Descendants().Attributes(Style + "name").Select(attribute => attribute.Value).ToArray(); Assert.Equal(names.Length, names.Distinct().Count());
    }

    /// <summary>没有区域前缀仍保持阅读器默认区域，不擅自固定为当前线程区域。</summary>
    /// <param name="code">未指定区域的数据码。</param>
    [Theory]
    [InlineData("0.00")] [InlineData("yyyy-mm-dd")]
    public async Task MissingLocaleDoesNotAcquireAttributes(string code)
    {
        XDocument package = await ExportAsync(code);
        Assert.DoesNotContain(package.Descendants().Attributes(), attribute => attribute.Name.Namespace == Number && attribute.Name.LocalName is "language" or "country" or "script" or "rfc-language-tag");
    }

    /// <summary>正式Prepare/Report流出口使用公共格式定义，未改变原始数值或准备结果身份。</summary>
    [Fact]
    public async Task FormalReportUsesCrossPartDataReferences()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"parameters":[{"name":"Amount"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","width":100,"height":10,"expression":"[Parameters.Amount]","valueFormat":{"kind":"Custom","format":"N2"},"formatString":"[$-407]0.00;(0.00)"}]}]}]}
            """, "common-style.json");
        report.SetParameter("Amount", -1234.5); await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument package = OdsPackageTestReader.Read(output.ToArray());
        Assert.Equal(2, Common(package).Elements(Number + "number-style").Count());
        Assert.Equal("-1234.5", Assert.Single(Content(package).Descendants(Table + "table-cell").Where(element => element.Attribute(Office + "value-type") is not null)).Attribute(Office + "value")?.Value);
        Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>无数据格式的空工作簿不凭空新增公共格式，仍保留唯一兜底表。</summary>
    [Fact]
    public async Task EmptyBookKeepsEmptyCommonStyleSet()
    {
        XDocument package = OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = new() })).Content);
        Assert.Empty(Common(package).Elements()); Assert.Single(Content(package).Descendants(Table + "table"));
    }

    /// <summary>读取真实content.xml根，不能把测试视图根误当ODF部件。</summary>
    private static XElement Content(XDocument package) => package.Root!.Element(Office + "document-content")!;
    /// <summary>读取真实styles.xml公共容器，作用域断言沿该原始层级完成。</summary>
    private static XElement Common(XDocument package) => package.Root!.Element(Office + "document-styles")!.Element(Office + "styles")!;
    /// <summary>合成一格准备布局，不调用外部数据源或客户端。</summary>
    private static ReportLayoutDocument Layout(string code) => new() { Pages = [new() { Width = 120, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 100, 8), FormatString = code, Content = new TextLayoutContent { Text = "准备显示", NumericValue = 1234.5 } }] }] }] };
    /// <summary>生成真实包后保留两个部件的原始层级供查询。</summary>
    private static async Task<XDocument> ExportAsync(string code) => OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code) })).Content);
}

using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>显式原生业务层级迁移的实际加载、注册、主从预览及产品模板三格式重载。</summary>
public sealed class FrxBusinessObjectConversionTests
{
    private static async Task<string> SourceAsync() => await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-native-business-hierarchy.frx"));
    private static ReportLoadOptions ConversionOptions() => new() { ConvertBusinessObjectHierarchy = true, RejectUnsupportedContent = true };

    /// <summary>真实业务门面只在显式迁移时接受原生层级；两张无自然键单据、子行父导航和三格式保存重载一致。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task ConvertedHierarchyPreparesAndRoundTrips(string format)
    {
        string source = (await SourceAsync()).Replace("[Orders.显示明细.Label]", "[Orders.显示明细.Label] / [Orders.Name]", StringComparison.Ordinal);
        using Report report = new();
        ReportLoadOptions options = ConversionOptions();
        await report.LoadContentAsync(source, "native.frx", options);
        Assert.Empty(options.Diagnostics);
        Voucher first = new() { Name = "甲单", Lines = [new() { Label = "甲明细" }] };
        Voucher second = new() { Name = "乙单", Lines = [new() { Label = "乙明细" }] };
        report.RegisterData(new[] { first, second }, "Orders", maxNestingLevel: 1);
        Assert.Equal(0, first.Reads); Assert.Equal(0, second.Reads);
        string[] expected = ["甲单", "甲明细 / 甲单", "乙单", "乙明细 / 乙单"];
        Assert.Equal(expected, Values(await report.PrepareAsync()));
        Assert.Equal(1, first.Reads); Assert.Equal(1, second.Reads);
        var frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        string saved = await report.SaveToStringAsync("converted." + format);
        Assert.DoesNotContain("甲单", saved);
        await report.LoadContentAsync(saved, "converted." + format);
        Assert.Equal(expected, Values(await report.PrepareAsync()));
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        Assert.Equal(2, first.Reads); Assert.Equal(2, second.Reads);
    }

    /// <summary>迁移并非放宽导入；脚本、歧义、跨集合或不合法父带在替换旧文档之前拒绝。</summary>
    [Theory]
    [InlineData("script")]
    [InlineData("relation")]
    [InlineData("cross-child")]
    [InlineData("missing-field")]
    [InlineData("brackets")]
    [InlineData("reserved")]
    [InlineData("wrong-reference")]
    [InlineData("field-alias")]
    [InlineData("outside-context")]
    public async Task UnsupportedConversionKeepsPreviousTemplate(string kind)
    {
        string source = await SourceAsync();
        source = kind switch
        {
            "script" => source.Replace("<Dictionary>", "<ScriptText>private string secret = \"do-not-disclose\";</ScriptText><Dictionary>", StringComparison.Ordinal),
            "relation" => source.Replace("Name=\"Detail\" DataSource", "Relation=\"Old\" Name=\"Detail\" DataSource", StringComparison.Ordinal),
            "cross-child" => source.Replace("Text=\"[Orders.Name]\"", "Text=\"[Orders.显示明细.Label]\"", StringComparison.Ordinal),
            "missing-field" => source.Replace("[Orders.显示明细.Label]", "[Orders.显示明细.Missing]", StringComparison.Ordinal),
            "brackets" => source.Replace("Name=\"DetailText\"", "Name=\"DetailText\" Brackets=\"{,}\"", StringComparison.Ordinal),
            "wrong-reference" => source.Replace("PropName=\"Lines\"", "PropName=\"Lines\" ReferenceName=\"Orders.Other\"", StringComparison.Ordinal),
            "field-alias" => source.Replace("<Column Name=\"Label\"", "<Column Name=\"Other\" Alias=\"Label\" /><Column Name=\"Label\"", StringComparison.Ordinal),
            "outside-context" => source.Replace("<DataBand Name=\"Master\"", "<ReportTitleBand Name=\"Title\" Height=\"18.9\"><TextObject Name=\"T\" Text=\"[Orders.Name]\" /></ReportTitleBand><DataBand Name=\"Master\"", StringComparison.Ordinal),
            _ => source.Replace("Column Name=\"Label\"", "Column Name=\"__ArtsReportRowId\"", StringComparison.Ordinal),
        };
        using Report report = await Report.FromStringAsync("""{"name":"已有模板","pages":[]}""");
        var previous = report.Document;
        ReportLoadOptions options = ConversionOptions();
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadContentAsync(source, "native.frx", options));
        Assert.Contains("FRX_BUSINESS_OBJECT_CONVERSION_UNSUPPORTED", error.Message);
        Assert.DoesNotContain("do-not-disclose", error.Message);
        Assert.Same(previous, report.Document); Assert.Single(options.Diagnostics);
    }

    /// <summary>普通业务入口不能借新增选项关闭严格检查。</summary>
    [Fact]
    public async Task FacadeDoesNotAllowPermissiveLoadOptions()
    {
        using Report report = new();
        await Assert.ThrowsAsync<ArgumentException>(() => report.LoadContentAsync("<Report />", "a.frx", new ReportLoadOptions { ConvertBusinessObjectHierarchy = true }));
    }

    /// <summary>原生内部名和注册名含空格时使用共享编码内部名，表达式及DataBand引用同步迁移。</summary>
    [Fact]
    public async Task NativeNamesWithSpacesUseSafeInternalNames()
    {
        string source = (await SourceAsync()).Replace("Header1", "Header with spaces", StringComparison.Ordinal)
            .Replace("ReferenceName=\"Orders\"", "ReferenceName=\"Orders Collection\"", StringComparison.Ordinal)
            .Replace("[Orders.", "[Orders Collection.", StringComparison.Ordinal);
        using Report report = new();
        await report.LoadContentAsync(source, "native.frx", ConversionOptions());
        report.RegisterData(new[] { new Voucher { Name = "甲单", Lines = [new() { Label = "甲明细" }] } }, "Orders Collection", 1);
        Assert.Equal(new[] { "甲单", "甲明细" }, Values(await report.PrepareAsync()));
        Assert.All(report.Document.DataSources, item => Assert.DoesNotContain(' ', item.Name));
    }

    /// <summary>原生字段的Name、Alias和实际PropName各司其职，不能用显示文字读取DTO属性。</summary>
    [Fact]
    public async Task FieldAliasAndPropertyNameResolveActualValue()
    {
        string source = (await SourceAsync()).Replace("Column Name=\"Label\"", "Column Name=\"Description\" Alias=\"说明\" PropName=\"Label\"", StringComparison.Ordinal)
            .Replace("显示明细.Label", "显示明细.说明", StringComparison.Ordinal);
        using Report report = new();
        await report.LoadContentAsync(source, "native.frx", ConversionOptions());
        report.RegisterData(new[] { new Voucher { Name = "甲单", Lines = [new() { Label = "实际说明" }] } }, "Orders", 1);
        Assert.Equal(new[] { "甲单", "实际说明" }, Values(await report.PrepareAsync()));
    }

    /// <summary>孙集合行可同时导航直接父行和根行，路径不以同名业务字段或自然键猜测。</summary>
    [Fact]
    public async Task GrandchildNavigatesBothAncestorRows()
    {
        XDocument xml = XDocument.Parse(await SourceAsync());
        xml.Descendants("BusinessObjectDataSource").Single(element => (string?)element.Attribute("Name") == "Detail1").Add(
            XElement.Parse("""<BusinessObjectDataSource Name="Sub1" Alias="子项" PropName="Items" Enabled="true"><Column Name="Value" DataType="System.String" /></BusinessObjectDataSource>"""));
        xml.Descendants("DataBand").Single(element => (string?)element.Attribute("Name") == "Detail").Add(
            XElement.Parse("""<DataBand Name="Sub" DataSource="Sub1" Height="18.9"><TextObject Name="SubText" Width="200" Height="18.9" Text="[Orders.显示明细.子项.Value] / [Orders.显示明细.Label] / [Orders.Name]" /></DataBand>"""));
        using Report report = new();
        await report.LoadContentAsync(xml.ToString(), "native.frx", ConversionOptions());
        Voucher[] rows = [new() { Name = "甲", Lines = [new() { Label = "甲明细", Items = [new() { Value = "甲项" }] }] }, new() { Name = "乙", Lines = [new() { Label = "乙明细", Items = [new() { Value = "乙项" }] }] }];
        report.RegisterData(rows, "Orders", 1);
        Assert.Equal(new[] { "甲", "甲明细", "甲项 / 甲明细 / 甲", "乙", "乙明细", "乙项 / 乙明细 / 乙" }, Values(await report.PrepareAsync()));
    }

    /// <summary>复杂包装属性的显示链与真实链分离，包装对象不创建虚假父行。</summary>
    [Fact]
    public async Task WrapperPropertyKeepsRealParentIdentity()
    {
        XDocument xml = XDocument.Parse(await SourceAsync());
        XElement detail = xml.Descendants("BusinessObjectDataSource").Single(element => (string?)element.Attribute("Name") == "Detail1");
        XElement parent = detail.Parent!;
        detail.Remove();
        parent.Add(new XElement("Column", new XAttribute("Name", "VisibleCare"), new XAttribute("PropName", "Care"), new XAttribute("DataType", "System.Object"), detail));
        xml.Descendants("TextObject").Single(element => (string?)element.Attribute("Name") == "DetailText").SetAttributeValue("Text", "[Orders.VisibleCare.显示明细.Label] / [Orders.Name]");
        using Report report = new();
        await report.LoadContentAsync(xml.ToString(), "native.frx", ConversionOptions());
        WrappedVoucher[] rows = [new() { Name = "甲", Care = new() { Lines = [new() { Label = "甲明细" }] } }, new() { Name = "乙", Care = new() { Lines = [new() { Label = "乙明细" }] } }];
        report.RegisterData(rows, "Orders", 1);
        Assert.Equal(2, report.Document.DataSources.Count);
        Assert.Equal(new[] { "甲", "甲明细 / 甲", "乙", "乙明细 / 乙" }, Values(await report.PrepareAsync()));
    }

    /// <summary>关闭表达式的文字原样保留，表达式内字符串不被当作字段引用改写。</summary>
    [Fact]
    public async Task LiteralTextAndQuotedFieldTokensRemainLiteral()
    {
        XDocument xml = XDocument.Parse(await SourceAsync());
        var text = xml.Descendants("TextObject").Single(element => (string?)element.Attribute("Name") == "DetailText");
        text.SetAttributeValue("Text", "[Orders.Name]"); text.SetAttributeValue("AllowExpressions", false);
        using Report report = new();
        await report.LoadContentAsync(xml.ToString(), "native.frx", ConversionOptions());
        report.RegisterData(new[] { new Voucher { Name = "甲", Lines = [new() { Label = "明细" }] } }, "Orders", 1);
        Assert.Equal(new[] { "甲", "[Orders.Name]" }, Values(await report.PrepareAsync()));
        text.SetAttributeValue("AllowExpressions", true); text.SetAttributeValue("Text", "[\"[Orders.Name]\"]");
        await report.LoadContentAsync(xml.ToString(), "native.frx", ConversionOptions());
        Assert.Equal(new[] { "甲", "[Orders.Name]" }, Values(await report.PrepareAsync()));
    }

    /// <summary>预取消不替换原文档，转换仍遵守统一加载取消契约。</summary>
    [Fact]
    public async Task CanceledConversionKeepsPreviousDocument()
    {
        using Report report = await Report.FromStringAsync("""{"pages":[]}""");
        var previous = report.Document;
        using CancellationTokenSource cancellation = new(); cancellation.Cancel();
        string source = await SourceAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadContentAsync(source, "native.frx", ConversionOptions(), cancellation.Token));
        Assert.Same(previous, report.Document);
    }

    /// <summary>第二张没有明细也不复用上一单数据，根行仍独立输出。</summary>
    [Fact]
    public async Task EmptySecondCollectionDoesNotReuseFirstDetails()
    {
        using Report report = new();
        await report.LoadContentAsync(await SourceAsync(), "native.frx", ConversionOptions());
        report.RegisterData(new[] { new Voucher { Name = "甲", Lines = [new() { Label = "甲明细" }] }, new Voucher { Name = "乙" } }, "Orders", 1);
        Assert.Equal(new[] { "甲", "甲明细", "乙" }, Values(await report.PrepareAsync()));
    }

    /// <summary>过滤和排序使用当前子行字段，不因原生层级别名而失效或读取整个集合。</summary>
    [Fact]
    public async Task ChildFilterAndSortUseConvertedFieldContext()
    {
        XDocument xml = XDocument.Parse(await SourceAsync());
        var detail = xml.Descendants("DataBand").Single(element => (string?)element.Attribute("Name") == "Detail");
        detail.SetAttributeValue("Filter", "[Orders.显示明细.Label] != \"SKIP\"");
        detail.Add(new XElement("Sort", new XElement("Sort", new XAttribute("Expression", "[Orders.显示明细.Label]"))));
        using Report report = new();
        await report.LoadContentAsync(xml.ToString(), "native.frx", ConversionOptions());
        report.RegisterData(new[] { new Voucher { Name = "甲", Lines = [new() { Label = "Z" }, new() { Label = "SKIP" }, new() { Label = "A" }] } }, "Orders", 1);
        Assert.Equal(new[] { "甲", "A", "Z" }, Values(await report.PrepareAsync()));
    }

    /// <summary>DataColumn原生可不含方括号，迁移后仍交给唯一字段上下文读取，不忽略这类常见绑定。</summary>
    [Fact]
    public async Task BareDataColumnIsConvertedAndEvaluated()
    {
        string source = (await SourceAsync()).Replace("Text=\"[Orders.显示明细.Label]\"", "Text=\"\" DataColumn=\"Orders.显示明细.Label\"", StringComparison.Ordinal);
        using Report report = new();
        await report.LoadContentAsync(source, "native.frx", ConversionOptions());
        report.RegisterData(new[] { new Voucher { Name = "甲", Lines = [new() { Label = "实际说明" }] } }, "Orders", 1);
        Assert.Equal(new[] { "甲", "实际说明" }, Values(await report.PrepareAsync()));
    }

    /// <summary>层级迁移不能绕过原有组件严格审计，未知插件仍报告原始对象路径。</summary>
    [Fact]
    public async Task ConversionDoesNotBypassExistingStrictComponentAudit()
    {
        string source = (await SourceAsync()).Replace("</ReportPage>", "<PluginObject Name=\"Unknown\" /></ReportPage>", StringComparison.Ordinal);
        using Report report = new();
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadContentAsync(source, "native.frx", ConversionOptions()));
        Assert.Contains("FRX_ELEMENT_SKIPPED", error.Message); Assert.Contains("Unknown", error.Message);
    }

    /// <summary>显式迁移失败即使在低层宽松审阅也不能返回半转换模型。</summary>
    [Fact]
    public async Task PermissiveLowLevelConversionStillRejectsInvalidPlan()
    {
        string source = (await SourceAsync()).Replace("PropName=\"Lines\"", "PropName=\"Lines\" ReferenceName=\"Orders.Other\"", StringComparison.Ordinal);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(source));
        ReportLoadOptions options = new() { ConvertBusinessObjectHierarchy = true };
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(stream, options));
        Assert.Contains("FRX_BUSINESS_OBJECT_CONVERSION_UNSUPPORTED", error.Message); Assert.Contains("第 ", error.Message);
        Assert.Single(options.Diagnostics);
    }

    private static string[] Values(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
        .Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();

    /// <summary>无自然键的合成表头。</summary>
    public sealed class Voucher
    {
        private readonly VoucherLine[] _lines = [];
        /// <summary>合成名称。</summary>
        public string Name { get; init; } = "";
        /// <summary>实际明细读取次数，注册不得读取。</summary>
        public int Reads;
        /// <summary>可观察的实际业务明细。</summary>
        public VoucherLine[] Lines { get { Reads++; return _lines; } init { _lines = value; } }
    }

    /// <summary>合成明细。</summary>
    public sealed class VoucherLine
    {
        /// <summary>明细说明。</summary>
        public string Label { get; init; } = "";
        /// <summary>合成孙集合。</summary>
        public VoucherItem[] Items { get; init; } = [];
    }

    /// <summary>合成孙行。</summary>
    public sealed class VoucherItem
    {
        /// <summary>合成值。</summary>
        public string Value { get; init; } = "";
    }

    /// <summary>复杂属性包装的表头。</summary>
    public sealed class WrappedVoucher
    {
        /// <summary>合成名称。</summary>
        public string Name { get; init; } = "";
        /// <summary>复杂属性，不是单独序列。</summary>
        public VoucherCare Care { get; init; } = new();
    }

    /// <summary>非行包装类型。</summary>
    public sealed class VoucherCare
    {
        /// <summary>真实明细集合。</summary>
        public VoucherLine[] Lines { get; init; } = [];
    }
}

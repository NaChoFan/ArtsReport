using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Serialization;
using ArtsReport.Server;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>业务对象字段路径和隐式层级不能在导入时静默改变含义。</summary>
public sealed class FrxBusinessObjectStructureTests
{
    /// <summary>每层PropName相对所属对象；顶层产品生成的完整路径仍可原样往返。</summary>
    [Theory]
    [InlineData("", "", "Address.City")]
    [InlineData("PropName=\"Care\"", "", "Care.City")]
    [InlineData("", "PropName=\"Caption\"", "Address.Caption")]
    [InlineData("PropName=\"Care\"", "PropName=\"Caption\"", "Care.Caption")]
    [InlineData("PropName=\"Care.Contact\"", "PropName=\"Label\"", "Care.Contact.Label")]
    public async Task NestedPropertySegmentsComposeAndRoundTrip(string parent, string child, string expected)
    {
        string xml = $"""
            <Report><Dictionary><BusinessObjectDataSource Name="Orders" ReferenceName="Orders">
              <Column Name="Address" {parent} DataType="System.Object">
                <Column Name="City" {child} DataType="System.String" />
              </Column>
            </BusinessObjectDataSource></Dictionary></Report>
            """;
        FrxReportTemplateSerializer serializer = new();
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        var report = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        Assert.Equal(expected, report.DataSources.Single().Fields.Single(field => field.Name == "City").Path);
        await AssertActualValueAsync(report);
        using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var restored = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        Assert.Equal(expected, restored.DataSources.Single().Fields.Single(field => field.Name == "City").Path);
        await AssertActualValueAsync(restored);
    }

    /// <summary>用现有解析器读取实际嵌套字段，排除仅改变模型字符串但运行时仍读错的假通过。</summary>
    private static async Task AssertActualValueAsync(ReportDocument report)
    {
        Dictionary<string, object?> address = new() { ["City"] = "挂号窗口", ["Caption"] = "挂号窗口" };
        Dictionary<string, object?> care = new()
        {
            ["City"] = "挂号窗口", ["Caption"] = "挂号窗口",
            ["Contact"] = new Dictionary<string, object?> { ["Label"] = "挂号窗口" },
        };
        var row = new Dictionary<string, object?> { ["Address"] = address, ["Care"] = care };
        ReportDataResolveOptions options = new();
        options.ObjectSources["Orders"] = new[] { row };
        var table = await new ObjectDataSourceResolver().ResolveAsync(report.DataSources.Single(), options);
        Assert.Equal("挂号窗口", Assert.Single(table.Rows).Get("City"));
    }

    private const string NestedObjects = """
        <Report>
          <Dictionary>
            <BusinessObjectDataSource Name="Orders" ReferenceName="Orders">
              <BusinessObjectDataSource Name="Lines1" Alias="Lines" PropName="Lines" Enabled="true">
                <Column Name="Description" DataType="System.String" />
              </BusinessObjectDataSource>
            </BusinessObjectDataSource>
          </Dictionary>
        </Report>
        """;

    /// <summary>宽松导入保留历史行为但必须报告隐式父子含义丢失，不泄露属性值。</summary>
    [Fact]
    public async Task ImplicitBusinessHierarchyReportsLoss()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(NestedObjects));
        ReportLoadOptions options = new();
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Equal(2, report.DataSources.Count);
        var diagnostic = Assert.Single(options.Diagnostics);
        Assert.Equal("FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED", diagnostic.Code);
        Assert.EndsWith("BusinessObjectDataSource[Orders]/BusinessObjectDataSource[Lines1]", diagnostic.Path);
        Assert.Equal(4, diagnostic.Line);
        Assert.True(diagnostic.Column > 0);
    }

    /// <summary>严格接入不能把没有显式Relation的原生子集合误认成无损模板。</summary>
    [Fact]
    public async Task StrictImportRejectsImplicitBusinessHierarchy()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(NestedObjects));
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            new FrxReportTemplateSerializer().ReadAsync(input, options));
        Assert.Contains("FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED", error.Message);
        Assert.Contains("第 4 行", error.Message);
        Assert.Single(options.Diagnostics);
    }

    /// <summary>业务加载失败保留可用文档，不把层级丢失带到后续预览打印。</summary>
    [Fact]
    public async Task FacadeKeepsPreviousDocumentAfterHierarchyFailure()
    {
        using Report report = new();
        await report.LoadContentAsync("""{"name":"已用模板","pages":[{"bands":[]}]}""", "valid.json");
        var previous = report.Document;
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            report.LoadContentAsync(NestedObjects, "nested.frx"));
        Assert.Contains("FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED", error.Message);
        Assert.Same(previous, report.Document);
    }

    /// <summary>真实服务入口统一拒绝未映射层级，不能跳过诊断后导出貌似成功的空明细。</summary>
    [Theory]
    [InlineData("html")]
    [InlineData("pdf")]
    [InlineData("xlsx")]
    [InlineData("csv")]
    public async Task RuntimeExportsRejectImplicitHierarchy(string format)
    {
        ServerReportRenderRequest request = new() { TemplateContent = NestedObjects, TemplateFileName = "nested.frx" };
        ServerReportRenderService service = new();
        var error = await Assert.ThrowsAsync<ServerReportException>(() => format switch
        {
            "pdf" => service.ExportPdfAsync(request), "xlsx" => service.ExportXlsxAsync(request),
            "csv" => service.ExportCsvAsync(request), _ => service.RenderHtmlAsync(request),
        });
        Assert.Equal("REPORT_TEMPLATE_INVALID", error.Code);
        Assert.Contains("FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED", error.Message);
    }
}

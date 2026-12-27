using System.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Serialization;
using ArtsReport.Server;

namespace ArtsReport.Tests.Hosting;

/// <summary>服务端按编码取回模板后的多表渲染与打印边界，全部使用内存数据，不连接数据库或打印机。</summary>
public sealed class NamedRowSetRenderTests
{
    private readonly ServerReportRenderService _service = new();

    /// <summary>验证 JSON 和 XML 同时绑定两张表及参数，并按打印条件输出独立于普通导出的 PDF。</summary>
    /// <param name="fileName">选择本次读写的序列化器。</param>
    /// <returns>等待 HTML、打印 PDF 与导出 PDF 均完成的任务。</returns>
    [Theory]
    [InlineData("receipt.artsreport.json")]
    [InlineData("receipt.artsreport.xml")]
    public async Task NamedRowsOverrideQueriesAndPreservePrintPurpose(string fileName)
    {
        var request = await CreateRequestAsync(fileName);
        string html = Encoding.UTF8.GetString((await _service.RenderHtmlAsync(request)).Content);
        Assert.Contains("Order-01", html);
        Assert.Contains("Item-01", html);
        Assert.Contains("Store-01", html);
        Assert.DoesNotContain("TemplateSample", html);

        var print = await _service.RenderPrintPdfAsync(request);
        Assert.Equal("application/pdf", print.ContentType);
        string pdf = Encoding.Latin1.GetString(print.Content);
        Assert.Contains("https://example.org/print", pdf);
        Assert.DoesNotContain("https://example.org/export", pdf);
        string export = Encoding.Latin1.GetString((await _service.ExportPdfAsync(request)).Content);
        Assert.DoesNotContain("https://example.org/print", export);
        Assert.Contains("https://example.org/export", export);

        request.DataSources!["items"] = JsonSerializer.SerializeToElement(Array.Empty<object>());
        string empty = Encoding.UTF8.GetString((await _service.RenderHtmlAsync(request)).Content);
        Assert.DoesNotContain("Item-01", empty);
        Assert.DoesNotContain("TemplateSample", empty);
        Assert.Contains("Order-01", empty);
    }

    /// <summary>FRX 业务对象声明同样能用命名行集执行，不要求 FRX 自带连接。</summary>
    /// <returns>等待真实 FRX 加载、HTML 和 PDF 生成的任务。</returns>
    [Fact]
    public async Task NamedRowsSupportFrx()
    {
        ServerReportRenderRequest request = new()
        {
            TemplateFileName = "receipt.frx",
            TemplateContent = """
            <Report><Dictionary>
              <BusinessObjectDataSource Name="Items" ReferenceName="Items" Enabled="true">
                <Column Name="Name" DataType="System.String" />
              </BusinessObjectDataSource>
            </Dictionary><ReportPage Name="Page1">
              <DataBand Name="Detail" Height="36" DataSource="Items">
                <TextObject Name="NameText" Width="240" Height="30" Text="[Items.Name]" />
              </DataBand>
            </ReportPage></Report>
            """,
            DataSources = new() { ["Items"] = JsonSerializer.SerializeToElement(new[] { new { Name = "Item-FRX" } }) }
        };
        Assert.Contains("Item-FRX", Encoding.UTF8.GetString((await _service.RenderHtmlAsync(request)).Content));
        Assert.True((await _service.RenderPrintPdfAsync(request)).Content.AsSpan().StartsWith("%PDF"u8));
    }

    /// <summary>源名严格匹配启用集；任何一个源有误都不能用模板的原始记录补齐并打印。</summary>
    /// <param name="json">缺失、重复、多余、禁用或结构错误的行集。</param>
    /// <returns>等待数据校验错误通过统一错误码返回的任务。</returns>
    [Theory]
    [InlineData("""{"Orders":[]}""")]
    [InlineData("""{"Orders":[],"Items":[],"Disabled":[]}""")]
    [InlineData("""{"Orders":[],"Items":[],"Other":[]}""")]
    [InlineData("""{"Orders":[],"Items":[],"items":[]}""")]
    [InlineData("""{"Orders":[],"Items":"[]"}""")]
    [InlineData("""{"Orders":[],"Items":[null]}""")]
    [InlineData("""{"Orders":[],"Items":[{"Name":"a","name":"b"}]}""")]
    public async Task IncompleteOrAmbiguousRowsFail(string json)
    {
        var request = await CreateRequestAsync();
        request.DataSources = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        var error = await Assert.ThrowsAsync<ServerReportException>(() => _service.RenderPrintPdfAsync(request));
        Assert.Equal("REPORT_DATA_INVALID", error.Code);
    }

    /// <summary>在常规字典反序列化覆盖旧值前，拒绝原始 JSON 中出现的重复源名。</summary>
    /// <param name="other">重复名称的原样或大小写变化写法。</param>
    [Theory]
    [InlineData("Items")]
    [InlineData("items")]
    public void DuplicateKeysFailBeforeBinding(string other)
    {
        string json = $$$"""{"DataSources":{"Items":[{"Value":1}],"{{{other}}}":[]}}""";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ServerReportRenderRequest>(json));
    }

    /// <summary>拒绝混用旧字段和服务端路径，确保错误发生在读取文件之前。</summary>
    /// <returns>等待三类请求均返回输入错误。</returns>
    [Fact]
    public async Task ConflictingInputsFailBeforeLoading()
    {
        foreach (var request in new ServerReportRenderRequest[]
        {
            new() { DataSources = [], TemplatePath = "missing.frx" },
            new() { DataSources = [], DataSourceName = "Items" },
            new() { DataSources = [], DataJson = "[]" },
        })
        {
            var error = await Assert.ThrowsAsync<ServerReportException>(() => _service.RenderHtmlAsync(request));
            Assert.Contains("命名行集", error.Message);
        }
    }

    /// <summary>业务行给出图片路径时必须在底层文件输出器处理前失败，不能泄漏具体路径。</summary>
    /// <returns>等待动态图片验证失败的任务。</returns>
    [Fact]
    public async Task NamedRowsCannotSupplyPicturePaths()
    {
        var request = await CreateRequestAsync(picture: true);
        request.DataSources!["items"] = JsonSerializer.SerializeToElement(new[] { new { Name = "private/logo.png" } });
        var error = await Assert.ThrowsAsync<ServerReportException>(() => _service.RenderPrintPdfAsync(request));
        Assert.Equal("REPORT_DATA_INVALID", error.Code);
        Assert.DoesNotContain("private", error.Message);
    }

    /// <summary>制作含模板示例行、JSON 查询路径和对象声明的报表，两个表必须完全由本次传入的行集覆盖。</summary>
    /// <param name="fileName">流的模板格式提示，不写入磁盘。</param>
    /// <param name="picture">是否用当前行的名称作为动态图片来源。</param>
    /// <returns>可直接交给应用层的临时请求。</returns>
    private static async Task<ServerReportRenderRequest> CreateRequestAsync(string fileName = "receipt.json", bool picture = false)
    {
        var report = new ReportDocument
        {
            Parameters = [new() { Name = "Store", DefaultValue = "TemplateSample" }],
            DataSources =
            [
                new() { Name = "Orders", Kind = ReportDataSourceKind.Object },
                new() { Name = "Items", Kind = ReportDataSourceKind.Json, Query = "rows", Source = """{"rows":[{"Name":"TemplateSample"}]}""" },
                new() { Name = "Disabled", Enabled = false }
            ],
            Pages = [new() { Name = "Page1", Bands =
            [
                new() { Name = "Header", Height = 12, Kind = ReportBandKind.ReportTitle, Components =
                [
                    new TextObject { Name = "StoreText", Expression = "[Parameters.Store]", Width = 60, Height = 8, Printable = false,
                        Hyperlink = new() { Kind = ReportHyperlinkKind.Url, Value = "https://example.org/export" } }
                ] },
                new() { Name = "OrdersBand", Height = 12, Kind = ReportBandKind.Data, DataSourceName = "Orders", Components =
                [
                    new TextObject { Name = "OrderText", Expression = "[Fields.Name]", Width = 60, Height = 8, Exportable = false,
                        Hyperlink = new() { Kind = ReportHyperlinkKind.Url, Value = "https://example.org/print" } }
                ] },
                new() { Name = "ItemsBand", Height = 12, Kind = ReportBandKind.Data, DataSourceName = "Items", Components =
                [
                    new TextObject { Name = "ItemText", Expression = "[Fields.Name]", Width = 60, Height = 8 }
                ] }
            ] }]
        };
        if (picture) report.Pages[0].Bands[^1].Components.Add(new PictureObject
            { Name = "Logo", ImageSourceExpression = "[Fields.Name]", Left = 62, Width = 10, Height = 8 });
        await using MemoryStream stream = new();
        await new ReportTemplateService().SaveAsync(stream, fileName, report);
        return new()
        {
            TemplateContent = Encoding.UTF8.GetString(stream.ToArray()),
            TemplateFileName = fileName,
            Parameters = new() { ["Store"] = "Store-01" },
            DataSources = new()
            {
                ["Orders"] = JsonSerializer.SerializeToElement(new[] { new { Name = "Order-01" } }),
                ["items"] = JsonSerializer.SerializeToElement(new[] { new { Name = "Item-01" } })
            }
        };
    }
}

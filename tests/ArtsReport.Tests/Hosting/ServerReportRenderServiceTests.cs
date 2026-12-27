using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Fixtures;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Serialization;
using ArtsReport.Server;

namespace ArtsReport.Tests.Hosting;

/// <summary>
/// 包含服务端报表渲染测试。
/// </summary>
public sealed class ServerReportRenderServiceTests
{
    /// <summary>
    /// 验证服务端可以从模板内容和运行时 JSON 数据生成 HTML 预览。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncUsesRuntimeJsonData()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();

        ServerReportRenderResult result = await service.RenderHtmlAsync(request);
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.Equal("text/html; charset=utf-8", result.ContentType);
        Assert.Contains("生产测试商品", html, StringComparison.Ordinal);
        Assert.Contains("3", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证服务端可以从模板内容和运行时 JSON 数据生成 PDF。
    /// </summary>
    [Fact]
    public async Task ExportPdfAsyncUsesRuntimeJsonData()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();

        ServerReportRenderResult result = await service.ExportPdfAsync(request);

        Assert.Equal("application/pdf", result.ContentType);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(result.Content, 0, 4), StringComparison.Ordinal);
        Assert.NotEmpty(result.Content);
    }

    /// <summary>验证服务端按单次请求应用 PDF/A 与 Producer，不污染共享渲染器的其他请求。</summary>
    [Fact]
    public async Task ExportPdfAsyncAppliesRequestScopedPdfOptions()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();
        request.PdfOptions = new PdfExportOptions { PdfA = true, RasterDpi = 240, EncodingQuality = 95, Producer = "Server Request PDF" };

        ServerReportRenderResult result = await service.ExportPdfAsync(request);
        string pdf = Encoding.Latin1.GetString(result.Content);

        Assert.Contains("Server Request PDF", pdf, StringComparison.Ordinal);
        Assert.Contains("/OutputIntents", pdf, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证服务端可以从模板和运行时 JSON 数据生成 XLSX 工作簿。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportXlsxAsyncUsesRuntimeJsonData(bool fitToPage)
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();
        request.XlsxFitToPage = fitToPage;
        ServerReportRenderResult result = await service.ExportXlsxAsync(request);
        XlsxSchemaValidationTests.AssertPrintPolicy(result.Content, fitToPage);

        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", result.ContentType);
        Assert.Equal("report.xlsx", result.FileName);
        Assert.True(result.Content.Length > 500);
        Assert.Equal("PK", Encoding.ASCII.GetString(result.Content, 0, 2));
    }
    /// <summary>验证服务端可以从模板和运行时数据生成 DOCX 文档。</summary>
    [Fact]
    public async Task ExportDocxAsyncUsesRuntimeJsonData()
    {
        ServerReportRenderService service = new();
        ServerReportRenderResult result = await service.ExportDocxAsync(CreateRequest());

        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", result.ContentType);
        Assert.Equal("report.docx", result.FileName);
        Assert.True(result.Content.Length > 500);
        Assert.Equal("PK", Encoding.ASCII.GetString(result.Content, 0, 2));
    }
    /// <summary>
    /// 验证 HTML 预览覆盖图片、表格和页脚。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncCoversPictureTableAndFooter()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = await CreateFactoryReportRequestAsync();

        ServerReportRenderResult result = await service.RenderHtmlAsync(request);
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.Contains("logo.png", html, StringComparison.Ordinal);
        Assert.Contains("数量", html, StringComparison.Ordinal);
        Assert.Contains("Page Footer", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证服务端可以加载 XML 模板并生成 HTML 预览。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncSupportsXmlTemplate()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = await CreateFactoryReportRequestAsync("factory.artsreport.xml");

        ServerReportRenderResult result = await service.RenderHtmlAsync(request);
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.Equal("text/html; charset=utf-8", result.ContentType);
        Assert.Contains("铅笔", html, StringComparison.Ordinal);
        Assert.Contains("Page Footer", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证多行数据会触发分页，并重复输出页眉页脚。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncPaginatesDataBandAndRepeatsHeaderFooter()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = await CreateFactoryReportRequestAsync();
        request.DataJson = CreateManyItemsJson(20);

        ServerReportRenderResult result = await service.RenderHtmlAsync(request);
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.True(CountOccurrences(html, "class=\"report-page\"") >= 2);
        Assert.True(CountOccurrences(html, "Page Footer") >= 2);
        Assert.Contains("商品20", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证服务端 PDF 导出覆盖图片和表格布局，并输出有效的 Skia PDF。
    /// </summary>
    [Fact]
    public async Task ExportPdfAsyncCoversPicturePlaceholderAndTable()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = await CreateFactoryReportRequestAsync();

        ServerReportRenderResult result = await service.ExportPdfAsync(request);
        string header = Encoding.ASCII.GetString(result.Content, 0, 8);

        Assert.StartsWith("%PDF-1.", header, StringComparison.Ordinal);
        Assert.True(result.Content.Length > 1_000);
    }

    /// <summary>
    /// 验证缺少模板时返回明确的服务端异常。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncValidatesTemplateInput()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = new();

        ServerReportException exception = await Assert.ThrowsAsync<ServerReportException>(() => service.RenderHtmlAsync(request));

        Assert.Equal("REPORT_REQUEST_INVALID", exception.Code);
        Assert.Equal("必须提供模板文件路径或模板内容。", exception.Message);
    }

    /// <summary>
    /// 验证空 JSON 数据仍可以生成可展示的 HTML 预览。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncSupportsEmptyRuntimeJsonData()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();
        request.DataJson = "[]";

        ServerReportRenderResult result = await service.RenderHtmlAsync(request);
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.Contains("销售明细示例", html, StringComparison.Ordinal);
        Assert.DoesNotContain("生产测试商品", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证运行时 JSON 数据无效时会返回稳定的数据错误码。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncWrapsInvalidJsonData()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();
        request.DataJson = "{ invalid json";

        ServerReportException exception = await Assert.ThrowsAsync<ServerReportException>(() => service.RenderHtmlAsync(request));

        Assert.Equal("REPORT_DATA_INVALID", exception.Code);
        Assert.Contains("数据源解析失败", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证多数据源请求缺少运行时数据源名称时会返回明确错误。
    /// </summary>
    [Fact]
    public async Task RenderHtmlAsyncRequiresDataSourceNameForMultipleDataSources()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = CreateRequest();
        request.DataSourceName = null;
        request.TemplateContent = request.TemplateContent!.Replace(
            "\"dataSources\": [",
            "\"dataSources\": [{ \"name\": \"Extra\", \"kind\": \"Json\", \"source\": \"[]\" },",
            StringComparison.Ordinal);

        ServerReportException exception = await Assert.ThrowsAsync<ServerReportException>(() => service.RenderHtmlAsync(request));

        Assert.Equal("REPORT_REQUEST_INVALID", exception.Code);
        Assert.Equal("报表包含多个数据源，必须指定 DataSourceName。", exception.Message);
    }

    private static ServerReportRenderRequest CreateRequest()
    {
        string template = File.ReadAllText(Path.Combine(GetRepositoryRoot(), "samples", "templates", "invoice.artsreport.json"));

        return new ServerReportRenderRequest
        {
            TemplateContent = template,
            TemplateFileName = "invoice.artsreport.json",
            DataSourceName = "Items",
            DataJson = """
            [
              {
                "Name": "生产测试商品",
                "Quantity": 3
              }
            ]
            """,
        };
    }

    private static async Task<ServerReportRenderRequest> CreateFactoryReportRequestAsync(string fileName = "factory.artsreport.json")
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        await using MemoryStream stream = new();
        await new ReportTemplateService().SaveAsync(stream, fileName, report);
        string template = Encoding.UTF8.GetString(stream.ToArray());

        return new ServerReportRenderRequest
        {
            TemplateContent = template,
            TemplateFileName = fileName,
            DataSourceName = "Items",
        };
    }

    private static string CreateManyItemsJson(int count)
    {
        StringBuilder builder = new();
        builder.Append('[');

        for (int index = 1; index <= count; index++)
        {
            if (index > 1)
            {
                builder.Append(',');
            }

            builder.Append("{\"Name\":\"商品");
            builder.Append(index);
            builder.Append("\",\"Quantity\":");
            builder.Append(index);
            builder.Append('}');
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static int CountOccurrences(string value, string text)
    {
        int count = 0;
        int index = 0;

        while ((index = value.IndexOf(text, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += text.Length;
        }

        return count;
    }

    private static string GetRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "samples")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到包含 samples 目录的仓库根目录。");
    }
}

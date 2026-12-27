using System.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Server;

namespace ArtsReport.Tests.Data;

/// <summary>运行时DataJson是内容而非文件路径，不能借导出接口读取宿主文件。</summary>
public sealed class RuntimeJsonBoundaryTests
{
    private static string FixturePath => Path.Combine(AppContext.BaseDirectory, "samples", "templates", "invoice.artsreport.json");

    /// <summary>使用仓库内非敏感JSON文件证明四种业务入口不会把DataJson解释为路径。</summary>
    [Theory]
    [InlineData("html")]
    [InlineData("pdf")]
    [InlineData("csv")]
    [InlineData("xlsx")]
    public async Task RuntimeDataJsonCannotReadExistingFile(string format)
    {
        Assert.True(File.Exists(FixturePath));
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = new()
        {
            TemplateContent = await File.ReadAllTextAsync(FixturePath), TemplateFileName = "invoice.json",
            DataSourceName = "Items", DataJson = FixturePath,
        };
        ServerReportException error = await Assert.ThrowsAsync<ServerReportException>(() => format switch
        {
            "pdf" => service.ExportPdfAsync(request),
            "csv" => service.ExportCsvAsync(request),
            "xlsx" => service.ExportXlsxAsync(request),
            _ => service.RenderHtmlAsync(request),
        });
        Assert.Equal("REPORT_DATA_INVALID", error.Code);
        Assert.Contains("Items", error.Message);
        Assert.DoesNotContain("销售明细示例", error.Message);
    }

    /// <summary>可信模板明确配置的文件数据源保留兼容性，不以禁用所有文件读取掩盖边界问题。</summary>
    [Fact]
    public async Task TrustedTemplateFileSourceRemainsAvailable()
    {
        ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Trusted", Kind = ReportDataSourceKind.Json, Source = FixturePath,
        }, new());
        Assert.Equal("销售明细示例", Assert.Single(table.Rows).Get("name"));
    }

    /// <summary>运行时覆盖在数据服务派生选项后仍生效，保留查询/类型声明且不改宿主模板。</summary>
    [Fact]
    public async Task InlineBindingFlowsThroughDataServiceWithoutChangingTemplate()
    {
        ReportDataSource source = new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = FixturePath, Query = "rows",
            Fields = [new ReportDataField { Name = "Amount", DataType = "Decimal" }],
        };
        ReportDataResolveOptions options = new();
        options.InlineJsonSources["orders"] = "{\"rows\":[{\"Amount\":12.5}]}";
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(new() { DataSources = [source] }, options);
        Assert.Equal(12.5m, Assert.IsType<decimal>(Assert.Single(Assert.Single(context.Tables).Rows).Get("Amount")));
        Assert.Equal(FixturePath, source.Source);
        Assert.Equal("rows", source.Query);
        Assert.Equal(ReportDataSourceKind.Json, source.Kind);
        Assert.Single(options.InlineJsonSources);
    }

    /// <summary>无效正文不回退到有效模板文件，文件名、空串、空白和坏JSON均明确失败。</summary>
    [Theory]
    [InlineData("path")]
    [InlineData("empty")]
    [InlineData("whitespace")]
    [InlineData("malformed")]
    public async Task InvalidInlineBindingNeverFallsBackToTemplateFile(string kind)
    {
        ReportDataResolveOptions options = new();
        options.InlineJsonSources["Orders"] = kind switch
        {
            "path" => FixturePath, "empty" => "", "whitespace" => "   ", _ => "{broken-json",
        };
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = FixturePath,
        }, options));
        Assert.Contains("Orders", error.Message);
    }

    /// <summary>JSON字符串里的路径是普通业务值，不应因看起来像路径而被拒绝或展开读取。</summary>
    [Fact]
    public async Task QuotedPathIsOnlyAStringValue()
    {
        ReportDataResolveOptions options = new();
        options.InlineJsonSources["Orders"] = JsonSerializer.Serialize(FixturePath);
        ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "must-not-be-read",
        }, options);
        ReportDataRow row = Assert.Single(table.Rows);
        Assert.Equal(FixturePath, row.Get("Value"));
        Assert.Null(row.Get("name"));
    }

    /// <summary>仅覆盖绑定名称匹配的源，不让上一来源的运行时内容泄漏到另一来源。</summary>
    [Fact]
    public async Task RuntimeBindingIsIsolatedBySourceName()
    {
        ReportDataResolveOptions options = new();
        options.InlineJsonSources["First"] = "[{\"Name\":\"运行时\"}]";
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(new()
        {
            DataSources =
            [
                new() { Name = "First", Kind = ReportDataSourceKind.Json, Source = "[]" },
                new() { Name = "Second", Kind = ReportDataSourceKind.Json, Source = "[{\"Name\":\"模板\"}]" },
            ],
        }, options);
        Assert.Equal("运行时", Assert.Single(context.Tables.Single(table => table.Name == "First").Rows).Get("Name"));
        Assert.Equal("模板", Assert.Single(context.Tables.Single(table => table.Name == "Second").Rows).Get("Name"));
    }

    /// <summary>同一个服务实例在拒绝非法请求后仍能处理正常JSON，不跨请求保留覆盖。</summary>
    [Fact]
    public async Task RejectedRequestDoesNotPoisonNextRender()
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = new()
        {
            TemplateContent = await File.ReadAllTextAsync(FixturePath), TemplateFileName = "invoice.json",
            DataSourceName = "Items", DataJson = FixturePath,
        };
        await Assert.ThrowsAsync<ServerReportException>(() => service.RenderHtmlAsync(request));
        request.DataJson = "[{\"Name\":\"正常业务数据\",\"Quantity\":1}]";
        string html = Encoding.UTF8.GetString((await service.RenderHtmlAsync(request)).Content);
        Assert.Contains("正常业务数据", html);
    }
}

using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Server;

namespace ArtsReport.Tests.Serialization;

/// <summary>报表字段大小写无关，JSON重复键必须明确拒绝而非选取首尾值。</summary>
public sealed class JsonDuplicatePropertyTests
{
    /// <summary>顶层、嵌套和数组对象中的重复字段使用统一数据异常，禁止泄漏业务值。</summary>
    [Theory]
    [InlineData("[{\"Name\":\"sensitive-first\",\"Name\":\"sensitive-last\"}]", "$[0]", "Name")]
    [InlineData("[{\"Name\":\"sensitive-first\",\"name\":\"sensitive-last\"}]", "$[0]", "name")]
    [InlineData("[{\"Customer\":{\"Amount\":1,\"amount\":2}}]", "$[0].Customer", "amount")]
    [InlineData("[{\"Lines\":[{\"Id\":1,\"Id\":2}]}]", "$[0].Lines[0]", "Id")]
    [InlineData("{\"Rows\":[],\"Rows\":[]}", "$", "Rows")]
    [InlineData("[{\"Name\":1,\"Na\\u006de\":2}]", "$[0]", "Name")]
    public async Task DuplicateKeysHaveSourceAndObjectPath(string json, string objectPath, string field)
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ResolveAsync(json));
        Assert.Contains("Orders", error.Message);
        Assert.Contains(objectPath, error.Message);
        Assert.Contains(field, error.Message);
        Assert.DoesNotContain("sensitive-first", error.ToString());
        Assert.DoesNotContain("sensitive-last", error.ToString());
    }

    /// <summary>不同对象可以有同名字段，不能用全局集合把正常多行数据当作重复键。</summary>
    [Fact]
    public async Task SameFieldInDifferentObjectsIsAllowed()
    {
        ReportDataTable table = await ResolveAsync("[{\"Name\":\"甲\",\"Customer\":{\"Id\":1}},{\"Name\":\"乙\",\"Customer\":{\"Id\":2}}]");
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("甲", table.Rows[0].Get("Name"));
        Assert.Equal("乙", table.Rows[1].Get("Name"));
    }

    /// <summary>不能通过Query跳过歧义对象，输入契约对整个JSON文档一致执行。</summary>
    [Fact]
    public async Task QueryCannotBypassDocumentValidation()
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Query = "rows",
            Source = "{\"rows\":[],\"Metadata\":{\"Id\":1,\"ID\":2}}",
        }, new()));
        Assert.Contains("$.Metadata", error.Message);
    }

    /// <summary>业务导出入口统一返回数据错误而非未分类异常，不回显重复字段的业务值。</summary>
    [Theory]
    [InlineData("html")]
    [InlineData("csv")]
    [InlineData("pdf")]
    [InlineData("xlsx")]
    public async Task ExportEndpointsClassifyDuplicateKeysAsDataError(string format)
    {
        ServerReportRenderService service = new();
        ServerReportRenderRequest request = new()
        {
            TemplateFileName = "duplicate.json",
            TemplateContent = """{"dataSources":[{"name":"Orders","kind":"Json","source":"[]"}],"pages":[]}""",
            DataSourceName = "Orders", DataJson = "[{\"Customer\":{\"Name\":\"sensitive-first\",\"NAME\":\"sensitive-last\"}}]",
        };
        ServerReportException error = await Assert.ThrowsAsync<ServerReportException>(() => format switch
        {
            "csv" => service.ExportCsvAsync(request), "pdf" => service.ExportPdfAsync(request),
            "xlsx" => service.ExportXlsxAsync(request), _ => service.RenderHtmlAsync(request),
        });
        Assert.Equal("REPORT_DATA_INVALID", error.Code);
        Assert.Contains("$[0].Customer", error.Message);
        Assert.DoesNotContain("sensitive-first", error.ToString());
        Assert.DoesNotContain("sensitive-last", error.ToString());
    }

    private static Task<ReportDataTable> ResolveAsync(string json) => new JsonDataSourceResolver().ResolveAsync(new()
    {
        Name = "Orders", Kind = ReportDataSourceKind.Json, Source = json,
    }, new());
}

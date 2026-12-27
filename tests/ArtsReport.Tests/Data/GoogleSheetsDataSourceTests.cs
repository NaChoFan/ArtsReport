using System.Net;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Data.GoogleSheets;

namespace ArtsReport.Tests.Data;

/// <summary>通过离线 HTTP 处理器核验 Google Sheets Values 请求、授权边界和矩形表映射。</summary>
public sealed class GoogleSheetsDataSourceTests
{
    /// <summary>验证精确 API 地址、区域编码、每次获取凭证、首行命名及行尾补空。无真实网络传输。</summary>
    /// <returns>两次独立解析后的表格和请求信息核对任务。</returns>
    [Fact]
    public async Task ValuesApiUsesBoundedHostRangeAndFreshCredentials()
    {
        var area = new GoogleSheetsRange("Orders", "Sheet_123-abc", "本月 O'Brien", "b2", "E5");
        var source = area.CreateDataSource();
        Assert.Empty(source.Source);
        Assert.Null(source.Query);
        Assert.Empty(source.Parameters);
        var report = new ReportDocument { DataSources = [source] };
        int credentials = 0;
        var transport = new GoogleSheetsTransportStub((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            var uri = Assert.IsType<Uri>(request.RequestUri);
            Assert.Equal("https://sheets.googleapis.com/v4/spreadsheets/Sheet_123-abc/values/" +
                Uri.EscapeDataString("'本月 O''Brien'!B2:E5") +
                "?majorDimension=ROWS&valueRenderOption=UNFORMATTED_VALUE&dateTimeRenderOption=SERIAL_NUMBER", uri.AbsoluteUri);
            Assert.Equal($"Bearer fake-token-{credentials}", request.Headers.Authorization?.ToString());
            Assert.DoesNotContain("fake-token", uri.AbsoluteUri);
            return Json("""
                {"range":"'本月 O''Brien'!B2:E5","majorDimension":"ROWS",
                 "values":[["编号","金额","完成","备注"],[9,19.25,true,"=A1"],[10,null,false],[]]}
                """);
        });
        using var resolver = new GoogleSheetsDataSourceResolver(
            _ => ValueTask.FromResult($"fake-token-{++credentials}"), transport, area);
        var service = new ReportDataService([resolver]);
        var options = new ReportDataResolveOptions
        {
            RestBaseAddress = "https://example.invalid",
            SendRestRequest = (_, _) => throw new InvalidOperationException("意外回退 REST"),
        };
        var table = Assert.Single((await service.ResolveAsync(report, options)).Tables);
        Assert.Equal("Orders", table.Name);
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal(9L, table.Rows[0].Get("编号"));
        Assert.Equal(19.25d, table.Rows[0].Get("金额"));
        Assert.Equal(true, table.Rows[0].Get("完成"));
        Assert.Equal("=A1", table.Rows[0].Get("备注"));
        Assert.Equal(false, table.Rows[1].Get("完成"));
        Assert.Null(table.Rows[1].Get("备注"));
        Assert.Null(table.Rows[2].Get("编号"));
        await service.ResolveAsync(report, options);
        Assert.Equal(2, transport.Requests);
        Assert.Equal(2, credentials);
    }

    /// <summary>宿主显式列名保留首行数据。全空区域即使缺少 values 也返回可用的空表。</summary>
    /// <returns>两种有效 ValueRange 的读取结果核对任务。</returns>
    [Fact]
    public async Task ExplicitColumnsKeepFirstRowAndAcceptEmptyResult()
    {
        var area = new GoogleSheetsRange("Orders", "abc", "Sheet1", "A1", "B2", ["Id", "Buyer"]);
        var source = area.CreateDataSource();
        Assert.Equal(new[] { "Id", "Buyer" }, source.Fields.Select(field => field.Name));
        bool empty = false;
        var transport = new GoogleSheetsTransportStub((_, _) => Json(empty
            ? """{"range":"Sheet1!A1:B2","majorDimension":"ROWS"}"""
            : """{"range":"Sheet1!A1:B2","majorDimension":"ROWS","values":[[1,"甲"]]}"""));
        using var resolver = new GoogleSheetsDataSourceResolver(Token, transport, area);
        var row = Assert.Single((await resolver.ResolveAsync(source, new())).Rows);
        Assert.Equal(1L, row.Get("Id"));
        Assert.Equal("甲", row.Get("Buyer"));
        empty = true;
        Assert.Empty((await resolver.ResolveAsync(source, new())).Rows);
    }

    /// <summary>所有携带模板请求配置或未登记的数据源都应在获取令牌之前拒绝。</summary>
    /// <returns>对所有未授权路径检查零令牌、零请求的任务。</returns>
    [Fact]
    public async Task TemplateCannotSetUrlRangeHeadersOrCredentials()
    {
        var area = Area();
        var transport = new GoogleSheetsTransportStub((_, _) => throw new InvalidOperationException("不应发送请求"));
        int calls = 0;
        using var resolver = new GoogleSheetsDataSourceResolver(
            _ => ValueTask.FromResult($"fake-{++calls}"), transport, area);
        Action<ReportDataSource>[] edits =
        [
            source => source.Name = "Other",
            source => source.Kind = ReportDataSourceKind.Sql,
            source => source.Enabled = false,
            source => source.Source = "https://example.invalid/other",
            source => source.Query = "range=A1:Z8000",
            source => source.ConnectionName = "Other",
            source => source.Parameters.Add(new() { Name = "Header:Authorization", DefaultValue = "fake" }),
        ];
        foreach (var edit in edits)
        {
            var source = area.CreateDataSource();
            edit(source);
            await Assert.ThrowsAsync<ReportDataSourceException>(() => resolver.ResolveAsync(source, new()));
        }
        Assert.Equal(0, calls);
        Assert.Equal(0, transport.Requests);
    }

    /// <summary>核对实际专用处理器开关，并用离线响应确认重定向和服务错误均不自动重试或泄漏正文。</summary>
    /// <param name="status">模拟的重定向、未授权、限流或服务不可用状态。</param>
    /// <returns>确认单次请求与脱敏错误的任务。</returns>
    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(308)]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task RedirectAndErrorResponsesAreNeverFollowed(int status)
    {
        using var handler = GoogleSheetsDataSourceResolver.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        var area = Area();
        var transport = new GoogleSheetsTransportStub((_, _) =>
        {
            var response = Json("private-response");
            response.StatusCode = (HttpStatusCode)status;
            response.Headers.Location = new Uri("https://example.invalid/redirect");
            return response;
        });
        using var resolver = new GoogleSheetsDataSourceResolver(Token, transport, area);
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => resolver.ResolveAsync(area.CreateDataSource(), new()));
        Assert.Equal(1, transport.Requests);
        Assert.Contains(status.ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message);
        Assert.DoesNotContain("private-response", error.ToString());
        Assert.DoesNotContain("fake-token", error.ToString());
        Assert.DoesNotContain("example.invalid", error.ToString());
    }

    /// <summary>拒绝错误范围、列优先、越界、重复列名、嵌套内容、过大正文和无效 JSON。</summary>
    /// <param name="body">模拟 API 响应，空值用于生成超限正文。</param>
    /// <returns>确认拒绝畸形响应而不返回部分数据。</returns>
    [Theory]
    [InlineData("""{"range":"Other!A1:B2","majorDimension":"ROWS"}""")]
    [InlineData("""{"range":"Sheet1!A1:B2","majorDimension":"COLUMNS"}""")]
    [InlineData("""{"range":"Sheet1!A1:B2","majorDimension":"ROWS","values":[["A","a"]]}""")]
    [InlineData("""{"range":"Sheet1!A1:B2","majorDimension":"ROWS","values":[["A","B"],[1,2,3]]}""")]
    [InlineData("""{"range":"Sheet1!A1:B2","majorDimension":"ROWS","values":[["A","B"],[1],[2]]}""")]
    [InlineData("""{"range":"Sheet1!A1:B2","majorDimension":"ROWS","values":[["A","B"],[{}]]}""")]
    [InlineData("invalid-json")]
    [InlineData(null)]
    public async Task RejectMalformedOrOversizedValueRanges(string? body)
    {
        var area = Area();
        var transport = new GoogleSheetsTransportStub((_, _) => Json(body ?? new string('x', 4 * 1024 * 1024 + 1)));
        using var resolver = new GoogleSheetsDataSourceResolver(Token, transport, area);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => resolver.ResolveAsync(area.CreateDataSource(), new()));
    }

    /// <summary>已取消、令牌包含换行、令牌获取失败时均不发送请求。</summary>
    /// <returns>令牌与取消错误不泄漏宿主上下文的验证任务。</returns>
    [Fact]
    public async Task InvalidCredentialsAndCancellationNeverReachHttp()
    {
        var area = Area();
        var transport = new GoogleSheetsTransportStub((_, _) => throw new InvalidOperationException("不应发送请求"));
        bool fail = false;
        using var resolver = new GoogleSheetsDataSourceResolver(
            _ => fail ? throw new InvalidOperationException("sensitive-value") : ValueTask.FromResult("invalid\r\nHeader: x"), transport, area);
        var source = area.CreateDataSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync(source, new(), new CancellationToken(true)));
        await Assert.ThrowsAsync<ReportDataSourceException>(() => resolver.ResolveAsync(source, new()));
        fail = true;
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => resolver.ResolveAsync(source, new()));
        Assert.DoesNotContain("sensitive-value", error.ToString());
        Assert.Equal(0, transport.Requests);
    }

    /// <summary>地址组成部分只能使用单个合法 ID、工作表原名及有界单元格，禁止模板片段。</summary>
    [Fact]
    public void RejectInvalidRangesAndDuplicateColumns()
    {
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "../other", "Sheet1", "A1", "B2"));
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "id", "Sheet1?x", "A1", "B2"));
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "id", "Sheet1", "A", "B2"));
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "id", "Sheet1", "B2", "A1"));
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "id", "Sheet1", "A1", "B2?key=x"));
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "id", "Sheet1", "A1", "Z10000"));
        Assert.Throws<ArgumentException>(() => new GoogleSheetsRange("Orders", "id", "Sheet1", "A1", "B2", ["Id", "ID"]));
    }

    /// <summary>定义内存响应使用的两行两列授权区域。</summary>
    /// <returns>不带宿主列名的测试区域。</returns>
    private static GoogleSheetsRange Area() => new("Orders", "abc", "Sheet1", "A1", "B2");

    /// <summary>返回固定离线标记，无需实际登录或外部凭据。</summary>
    /// <param name="token">本次调用的取消令牌。</param>
    /// <returns>无任何外部权限的伪令牌。</returns>
    private static ValueTask<string> Token(CancellationToken token) => ValueTask.FromResult("fake-token");

    /// <summary>在内存中创建独立响应，供专用处理器返回。</summary>
    /// <param name="body">模拟的 UTF-8 JSON 正文。</param>
    /// <returns>应由生产解析器释放的响应。</returns>
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };
}

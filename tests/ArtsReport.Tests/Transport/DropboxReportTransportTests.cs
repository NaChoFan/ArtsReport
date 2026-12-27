using System.Net;
using System.Text;
using System.Text.Json;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Transport;

namespace ArtsReport.Tests.Transport;

/// <summary>验证 Dropbox 严格新增上传、回执校验、敏感信息隔离和取消传播。全部请求均在内存中完成。</summary>
public sealed class DropboxReportTransportTests
{
    private static readonly RenderResult Report = new(RenderFormat.Pdf, "application/pdf", [0, 10, 128, 255]);
    private const string Path = "/报表/年度📄.pdf";
    private const string Receipt = """{"id":"id:mock","path_display":"/报表/年度📄.pdf","size":4}""";

    /// <summary>确认公共构造器使用的传输层不会自动发送到其他请求地址或保存 Cookie。</summary>
    [Fact]
    public void ProductionHandlerDoesNotRedirectOrUseCookies()
    {
        using var handler = CloudUploadClient.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

    /// <summary>通过传输服务上传两次，确认每次独立取令牌，保持原始内容和中文路径，且无法用元数据覆盖授权或写入模式。</summary>
    [Fact]
    public async Task ServiceSendsRawBytesWithStrictAddAndPerRequestToken()
    {
        var credentials = new List<string?>();
        byte[]? payload = null;
        string? address = null, mediaType = null, arguments = null, method = null;
        bool extraHeader = false;
        var handler = new DropboxTransportStub(async (request, cancellationToken) =>
        {
            method = request.Method.Method;
            address = request.RequestUri?.AbsoluteUri;
            credentials.Add(request.Headers.Authorization?.ToString());
            arguments = request.Headers.GetValues("Dropbox-API-Arg").Single();
            extraHeader = request.Headers.Contains("X-Extra");
            mediaType = request.Content!.Headers.ContentType?.MediaType;
            payload = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            return Reply(Receipt);
        });
        int issued = 0;
        using var transport = new DropboxReportTransport(_ => ValueTask.FromResult($"mock-token-{++issued}"), handler);
        var service = new ReportTransportService([transport]);
        var context = new ReportTransportContext { Target = Path, FileName = "other.pdf" };
        context.Metadata["Authorization"] = "Bearer from-metadata";
        context.Metadata["Dropbox-API-Arg"] = """{"mode":"overwrite"}""";
        context.Metadata["X-Extra"] = "from-metadata";

        var result = await service.SendAsync("dropbox", Report, context);
        await service.SendAsync("Dropbox", Report, context);

        Assert.Equal("Dropbox", result.TransportName);
        Assert.Equal(Path, result.Destination);
        Assert.Equal(Report.Content.LongLength, result.BytesSent);
        Assert.Equal("POST", method);
        Assert.Equal("https://content.dropboxapi.com/2/files/upload", address);
        Assert.Equal(new[] { "Bearer mock-token-1", "Bearer mock-token-2" }, credentials);
        Assert.Equal("application/octet-stream", mediaType);
        Assert.Equal(Report.Content, payload);
        Assert.False(extraHeader);
        Assert.NotNull(arguments);
        Assert.All(arguments, c => Assert.InRange(c, ' ', '~'));
        using var document = JsonDocument.Parse(arguments);
        var options = document.RootElement;
        Assert.Equal(Path, options.GetProperty("path").GetString());
        Assert.Equal("add", options.GetProperty("mode").GetString());
        Assert.False(options.GetProperty("autorename").GetBoolean());
        Assert.True(options.GetProperty("strict_conflict").GetBoolean());
        Assert.True(options.GetProperty("mute").GetBoolean());
        Assert.Equal(2, handler.Requests);
    }

    /// <summary>不接受目录、URL、相对段、空段或可能造成头部注入的控制字符，在获取令牌之前拒绝。</summary>
    /// <param name="target">无效远端路径。</param>
    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("report.pdf")]
    [InlineData("https://example.invalid/secret")]
    [InlineData("//other/report.pdf")]
    [InlineData("/dir/")]
    [InlineData("/dir/./report.pdf")]
    [InlineData("/dir/../report.pdf")]
    [InlineData("/dir\\report.pdf")]
    [InlineData("/dir\r\nX-Test: 1")]
    public async Task RejectsInvalidTargetsBeforeAcquiringCredentials(string target)
    {
        int issued = 0;
        var handler = new DropboxTransportStub((_, _) => Task.FromResult(Reply(Receipt)));
        using var transport = new DropboxReportTransport(_ => ValueTask.FromResult($"mock-token-{++issued}"), handler);
        await Assert.ThrowsAsync<ReportRenderingException>(() => transport.SendAsync(Report, new() { Target = target }));
        Assert.Equal(0, issued);
        Assert.Equal(0, handler.Requests);
    }

    /// <summary>任何重定向、路径冲突和服务失败均只发一次，错误不暴露响应、目标地址和访问令牌。</summary>
    /// <param name="status">模拟的失败状态码。</param>
    [Theory]
    [InlineData(301)]
    [InlineData(307)]
    [InlineData(401)]
    [InlineData(409)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task StopsOnRedirectConflictOrFailureWithoutExposingDetails(int status)
    {
        var handler = new DropboxTransportStub((_, _) =>
        {
            var response = Reply("""{"error_summary":"secret payload"}""");
            response.StatusCode = (HttpStatusCode)status;
            response.ReasonPhrase = "secret reason";
            response.Headers.Location = new Uri("https://example.invalid/secret");
            return Task.FromResult(response);
        });
        using var transport = new DropboxReportTransport(_ => ValueTask.FromResult("secret-token"), handler);
        var error = await Assert.ThrowsAsync<ReportRenderingException>(() =>
            transport.SendAsync(Report, new() { Target = "/secret.pdf" }));
        Assert.Contains($"HTTP {status}", error.Message);
        Assert.DoesNotContain("secret", error.ToString());
        Assert.Equal(1, handler.Requests);
    }

    /// <summary>只有令牌有效时才尝试发送，凭证回调和传输层抛出的敏感异常都不能泄露。</summary>
    /// <param name="failure">失败环节。</param>
    [Theory]
    [InlineData("provider")]
    [InlineData("invalid")]
    [InlineData("network")]
    public async Task HidesTokenAndNetworkErrors(string failure)
    {
        var handler = new DropboxTransportStub((_, _) => throw new HttpRequestException("secret network"));
        using var transport = new DropboxReportTransport(_ => failure switch
        {
            "provider" => throw new InvalidOperationException("secret refresh token"),
            "invalid" => ValueTask.FromResult("secret\r\nX-Test: value"),
            _ => ValueTask.FromResult("secret-token")
        }, handler);
        var error = await Assert.ThrowsAsync<ReportRenderingException>(() =>
            transport.SendAsync(Report, new() { Target = Path }));
        Assert.DoesNotContain("secret", error.ToString());
        Assert.Null(error.InnerException);
        Assert.Equal(failure == "network" ? 1 : 0, handler.Requests);
    }

    /// <summary>成功状态码不能代替对响应地址、类型、大小以及文件元数据的核对。</summary>
    /// <param name="failure">模拟的无效回执类型。</param>
    [Theory]
    [InlineData("address")]
    [InlineData("type")]
    [InlineData("size")]
    [InlineData("path")]
    [InlineData("identifier")]
    [InlineData("json")]
    [InlineData("limit")]
    public async Task RejectsUnconfirmedUpload(string failure)
    {
        using var other = new HttpRequestMessage(HttpMethod.Post, "https://example.invalid/secret");
        var handler = new DropboxTransportStub((_, _) =>
        {
            var response = Reply(failure switch
            {
                "size" => Receipt.Replace(":4", ":5"),
                "path" => Receipt.Replace("年度", "secret"),
                "identifier" => Receipt.Replace("id:mock", ""),
                "json" => "{secret",
                "limit" => Receipt + new string(' ', 65536),
                _ => Receipt
            });
            if (failure == "address") response.RequestMessage = other;
            if (failure == "type") response.Content.Headers.ContentType = new("text/html");
            return Task.FromResult(response);
        });
        using var transport = new DropboxReportTransport(_ => ValueTask.FromResult("mock-token"), handler);
        var error = await Assert.ThrowsAsync<ReportRenderingException>(() =>
            transport.SendAsync(Report, new() { Target = Path }));
        Assert.DoesNotContain("secret", error.ToString());
        Assert.Equal(1, handler.Requests);
    }

    /// <summary>在开始前、令牌回调和实际传输期间取消，保持原始调用者的取消信号且不重试。</summary>
    /// <param name="stage">触发取消的阶段。</param>
    [Theory]
    [InlineData("before")]
    [InlineData("provider")]
    [InlineData("upload")]
    public async Task PreservesCallerCancellation(string stage)
    {
        using var source = new CancellationTokenSource();
        int issued = 0;
        bool handlerCancelled = false;
        var handler = new DropboxTransportStub((_, token) =>
        {
            source.Cancel();
            handlerCancelled = token.IsCancellationRequested;
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Reply(Receipt));
        });
        using var transport = new DropboxReportTransport(token =>
        {
            issued++;
            if (stage == "provider") source.Cancel();
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult("mock-token");
        }, handler);
        if (stage == "before") source.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            transport.SendAsync(Report, new() { Target = Path }, source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
        Assert.Equal(stage == "before" ? 0 : 1, issued);
        Assert.Equal(stage == "upload" ? 1 : 0, handler.Requests);
        Assert.Equal(stage == "upload", handlerCancelled);
    }

    /// <summary>从内存字符串构造模拟 JSON 回执。</summary>
    /// <param name="body">模拟的响应正文。</param>
    /// <returns>可由各测试按需覆盖响应字段的内存消息。</returns>
    private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
}

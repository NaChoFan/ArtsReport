using System.Net;
using System.Text;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Transport;

namespace ArtsReport.Tests.Transport;

/// <summary>使用离线处理器验证 OneDrive 默认云盘新增文件的 URI、授权和失败处理。</summary>
public sealed class OneDriveReportTransportTests
{
    private static readonly RenderResult Report = new(RenderFormat.Pdf, "application/pdf", [1, 2, 3]);

    /// <summary>验证逐段编码、固定冲突策略、凭证和原始文件内容，隔离 Dropbox 的请求头。</summary>
    [Fact]
    public async Task PutsOnlyToCurrentUsersDriveWithConflictFail()
    {
        string? address = null, method = null, credential = null;
        bool extraHeaders = false;
        byte[]? bytes = null;
        var handler = new DropboxTransportStub(async (request, token) =>
        {
            address = request.RequestUri?.AbsoluteUri;
            method = request.Method.Method;
            credential = request.Headers.Authorization?.ToString();
            extraHeaders = request.Headers.Contains("Dropbox-API-Arg") || request.Headers.Contains("X-Extra");
            bytes = await request.Content!.ReadAsByteArrayAsync(token);
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("""{"id":"mock","name":"Q 1.pdf","size":3}""", Encoding.UTF8, "application/json")
            };
        });
        using var transport = new OneDriveReportTransport(_ => ValueTask.FromResult("graph-token"), handler);
        var service = new ReportTransportService([transport]);
        var context = new ReportTransportContext { Target = "/年报/Q 1.pdf" };
        context.Metadata["X-Extra"] = "secret";
        var receipt = await service.SendAsync("onedrive", Report, context);
        Assert.Equal("PUT", method);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/drive/root:/%E5%B9%B4%E6%8A%A5/Q%201.pdf:/content?@microsoft.graph.conflictBehavior=fail", address);
        Assert.Equal("Bearer graph-token", credential);
        Assert.False(extraHeaders);
        Assert.Equal(Report.Content, bytes);
        Assert.Equal("OneDrive", receipt.TransportName);
        Assert.Equal(context.Target, receipt.Destination);
        Assert.Equal(3L, receipt.BytesSent);
    }

    /// <summary>拒绝相对路径、用户提供的查询参数和二次编码的路径分隔符。</summary>
    /// <param name="target">无效路径。</param>
    [Theory]
    [InlineData("/a/../x.pdf")]
    [InlineData("/a:/content?@microsoft.graph.conflictBehavior=replace")]
    [InlineData("/a%2Fb.pdf")]
    [InlineData("/a./x.pdf")]
    public async Task RejectsUnsafePaths(string target)
    {
        var handler = new DropboxTransportStub((_, _) => throw new InvalidOperationException());
        using var transport = new OneDriveReportTransport(_ => ValueTask.FromResult("graph-token"), handler);
        await Assert.ThrowsAsync<ReportRenderingException>(() => transport.SendAsync(Report, new() { Target = target }));
        Assert.Equal(0, handler.Requests);
    }

    /// <summary>只接受新建成功并且文件名一致的回执，冲突和跳转均不重试。</summary>
    /// <param name="status">模拟状态码，201 时使用错误的文件名。</param>
    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(307)]
    [InlineData(409)]
    public async Task RejectsAmbiguousResultsWithoutRetry(int status)
    {
        var handler = new DropboxTransportStub((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent("""{"id":"mock","name":"secret.pdf","size":3}""", Encoding.UTF8, "application/json")
        }));
        using var transport = new OneDriveReportTransport(_ => ValueTask.FromResult("secret-token"), handler);
        var error = await Assert.ThrowsAsync<ReportRenderingException>(() =>
            transport.SendAsync(Report, new() { Target = "/file.pdf" }));
        Assert.DoesNotContain("secret", error.ToString());
        Assert.Equal(1, handler.Requests);
    }
}

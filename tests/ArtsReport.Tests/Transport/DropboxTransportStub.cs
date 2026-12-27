namespace ArtsReport.Tests.Transport;

/// <summary>仅在内存中检查 Dropbox 上传请求和构造模拟响应，绝不转交网络处理器。</summary>
internal sealed class DropboxTransportStub : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _reply;

    /// <summary>设置离线响应生成器。</summary>
    /// <param name="reply">接收本次上传及取消信号的异步测试回调。</param>
    internal DropboxTransportStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) => _reply = reply;

    /// <summary>获取已收到的请求次数，便于验证发送前拒绝和禁止自动重试。</summary>
    internal int Requests { get; private set; }

    /// <summary>交给测试回调生成响应并默认沿用原始请求，允许显式模拟地址变化。</summary>
    /// <param name="request">被测传输器生成的请求。</param>
    /// <param name="cancellationToken">客户端传递的取消信号。</param>
    /// <returns>模拟的上传接口响应。</returns>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        var response = await _reply(request, cancellationToken).ConfigureAwait(false);
        response.RequestMessage ??= request;
        return response;
    }
}

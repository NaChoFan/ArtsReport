namespace ArtsReport.Tests.Data;

/// <summary>只处理内存中的 Google Sheets 测试请求，从不委托给网络处理器。</summary>
internal sealed class GoogleSheetsTransportStub : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _reply;

    /// <summary>记录每个请求的断言和响应生成逻辑。</summary>
    /// <param name="reply">同步生成测试响应的函数，可在其中触发取消。</param>
    internal GoogleSheetsTransportStub(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply)
        => _reply = reply;

    /// <summary>获取已交给离线处理器的请求总数，用于核验拒绝时机和是否自动重试。</summary>
    internal int Requests { get; private set; }

    /// <summary>调用离线响应委托并沿用请求地址，允许测试显式覆盖最终地址模拟错误回显。</summary>
    /// <param name="request">解析器实际创建的请求。</param>
    /// <param name="cancellationToken">传输层收到的请求取消令牌。</param>
    /// <returns>已在内存中完成的响应。</returns>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        var response = _reply(request, cancellationToken);
        response.RequestMessage ??= request;
        return Task.FromResult(response);
    }
}

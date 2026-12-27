using System.Net.Http;
using System.Net.Http.Headers;

namespace ArtsReport.Rendering.Transport;

/// <summary>
/// 提供 HTTP Webhook / WebDAV / 对象存储预签名 URL 推送传输能力，受宿主网络委托或 HttpClient 控制。
/// </summary>
public sealed class WebhookReportTransport : IReportTransport
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? _sender;
    private readonly HttpClient? _httpClient;
    private readonly string _method;

    /// <summary>
    /// 使用宿主受控请求发送委托初始化 <see cref="WebhookReportTransport"/> 实例。
    /// </summary>
    /// <param name="sender">HTTP 发送委托。</param>
    /// <param name="method">HTTP 方法（默认 POST，支持 PUT）。</param>
    public WebhookReportTransport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sender, string method = "POST")
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
        _method = string.IsNullOrWhiteSpace(method) ? "POST" : method.ToUpperInvariant();
    }

    /// <summary>
    /// 使用宿主授权的 <see cref="HttpClient"/> 初始化 <see cref="WebhookReportTransport"/> 实例。
    /// </summary>
    /// <param name="httpClient">受控 HTTP 客户端。</param>
    /// <param name="method">HTTP 方法（默认 POST，支持 PUT）。</param>
    public WebhookReportTransport(HttpClient httpClient, string method = "POST")
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _method = string.IsNullOrWhiteSpace(method) ? "POST" : method.ToUpperInvariant();
    }

    /// <inheritdoc />
    public string Name => "Webhook";

    /// <inheritdoc />
    public async Task<ReportTransportResult> SendAsync(RenderResult renderResult, ReportTransportContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderResult);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (!Uri.TryCreate(context.Target, UriKind.Absolute, out Uri? targetUri) ||
            (!targetUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !targetUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ReportRenderingException("Webhook 传输目标必须为有效的 http 或 https 地址。");
        }

        using HttpRequestMessage request = new(new HttpMethod(_method), targetUri);
        ByteArrayContent content = new(renderResult.Content);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(renderResult.ContentType);
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = Path.GetFileName(context.FileName) };
        request.Content = content;

        foreach (KeyValuePair<string, string> entry in context.Metadata)
        {
            request.Headers.TryAddWithoutValidation(entry.Key, entry.Value);
        }

        using HttpResponseMessage response = _sender is not null
            ? await _sender(request, cancellationToken).ConfigureAwait(false)
            : await _httpClient!.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new ReportRenderingException($"Webhook 传输失败，HTTP 状态码：{(int)response.StatusCode}。");
        }

        return new ReportTransportResult(Name, targetUri.AbsoluteUri, renderResult.Content.Length, DateTimeOffset.UtcNow);
    }
}

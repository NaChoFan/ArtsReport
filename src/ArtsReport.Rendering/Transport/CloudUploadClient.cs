using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ArtsReport.Rendering.Transport;

/// <summary>统一校验云盘路径、隔离各实例的凭证与网络处理器，并验证一次性文件上传的结果。</summary>
internal sealed class CloudUploadClient : IDisposable
{
    private readonly Func<CancellationToken, ValueTask<string>> _getAccessToken;
    private readonly HttpClient _client;

    /// <summary>为每个提供者建立独立的网络和凭证上下文。</summary>
    /// <param name="getAccessToken">宿主授权回调。</param>
    /// <param name="handler">可选离线处理器。</param>
    internal CloudUploadClient(Func<CancellationToken, ValueTask<string>> getAccessToken, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(getAccessToken);
        _getAccessToken = getAccessToken;
        _client = new HttpClient(handler ?? CreateHandler()) { MaxResponseContentBufferSize = 64 * 1024 };
    }

    /// <summary>检查宿主提供的路径和内容大小。校验完成后才能读取令牌。</summary>
    /// <param name="renderResult">待发送的渲染结果。</param>
    /// <param name="context">宿主传入的上下文。</param>
    /// <param name="limit">当前提供者允许的最大字节数。</param>
    /// <param name="cancellationToken">调用方取消信号。</param>
    /// <returns>经过校验的完整路径快照。</returns>
    internal static string Validate(RenderResult renderResult, ReportTransportContext context, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(renderResult);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        string path = context.Target;
        if (renderResult.Content.Length > limit)
            throw new ReportRenderingException($"单次云盘上传不能超过 {limit} 字节。");
        if (string.IsNullOrEmpty(path) || path.Length > 1024 || path[0] != '/' || path.Contains('\\') ||
            path.Any(char.IsControl) || path[1..].Split('/').Any(part => part.Length == 0 || part is "." or ".." || part.Trim() != part))
            throw new ReportRenderingException("请指定以 / 开头、包含文件名且不含空段和相对段的云盘路径。");

        // 无效代理项会被 JSON 编码器静默替换，必须在发送前拒绝，避免写到其他位置。
        for (int i = 0; i < path.Length; i++)
        {
            if (!char.IsSurrogate(path[i])) continue;
            if (!char.IsSurrogatePair(path, i))
                throw new ReportRenderingException("云盘目标路径含有无效的 Unicode 字符。");
            i++;
        }

        return path;
    }

    /// <summary>设置授权和原始文件，拒绝跳转、命名冲突、媒体类型错误或错误的文件回执。</summary>
    /// <param name="name">传输器名称。</param>
    /// <param name="request">由传输器创建的固定地址请求。</param>
    /// <param name="path">宿主批准的路径。</param>
    /// <param name="data">原始渲染字节。</param>
    /// <param name="expected">新建成功的状态码。</param>
    /// <param name="matches">按提供者协议确认回执中的文件名或路径。</param>
    /// <param name="cancellationToken">调用方取消信号。</param>
    /// <returns>经确认的上传回执。</returns>
    internal async Task<ReportTransportResult> SendAsync(string name, HttpRequestMessage request, string path, byte[] data,
        HttpStatusCode expected, Func<JsonElement, bool> matches, CancellationToken cancellationToken)
    {
        Uri? endpoint = request.RequestUri;
        string token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new ByteArrayContent(data);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        using var response = await UploadAsync(request, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw new ReportRenderingException($"{name} 拒绝写入，请检查文件冲突、路径和权限（HTTP 409）。");
        if (response.StatusCode != expected)
            throw new ReportRenderingException($"{name} 上传失败（HTTP {(int)response.StatusCode}）。");
        if (response.RequestMessage?.RequestUri != endpoint ||
            !string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            !await ConfirmAsync(response.Content, matches, data.Length, cancellationToken).ConfigureAwait(false))
            throw new ReportRenderingException($"无法确认 {name} 上传结果，请在重试前核对远端文件。");

        cancellationToken.ThrowIfCancellationRequested();
        return new ReportTransportResult(name, path, data.LongLength, DateTimeOffset.UtcNow);
    }

    /// <summary>每次上传独立取得令牌，隔离宿主回调中的敏感错误信息。</summary>
    /// <param name="cancellationToken">本次上传的取消信号。</param>
    /// <returns>可设置在 Bearer 请求头的原始令牌。</returns>
    private async ValueTask<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        string token;
        try
        {
            token = await _getAccessToken(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ReportRenderingException("宿主未能提供云盘访问令牌。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(token) || token.Length > 8192 ||
            token.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~+/=".Contains(c)))
            throw new ReportRenderingException("云盘访问令牌格式无效。");
        return token;
    }

    /// <summary>发送一次上传请求并限制回执缓冲量，隔离可能泄露请求详情的底层异常。</summary>
    /// <param name="request">已经附加当前令牌和原始文件的请求。</param>
    /// <param name="cancellationToken">本次上传的取消信号。</param>
    /// <returns>已缓冲的响应，由调用方释放。</returns>
    private async Task<HttpResponseMessage> UploadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ReportRenderingException("云盘网络请求失败、超时或回执过大，请在重试前核对远端文件。");
        }
    }

    /// <summary>只确认带文件标识、匹配路径和正确字节数的文件元数据，不向外返回原始响应。</summary>
    /// <param name="content">上传接口的 JSON 响应。</param>
    /// <param name="matches">提供者特定的文件标识校验。</param>
    /// <param name="size">原始报表字节数。</param>
    /// <param name="cancellationToken">本次上传的取消信号。</param>
    /// <returns>上传元数据是否与请求一致。</returns>
    private static async Task<bool> ConfirmAsync(HttpContent content, Func<JsonElement, bool> matches, int size, CancellationToken cancellationToken)
    {
        try
        {
            byte[] payload = await content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(payload);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(id.GetString()) &&
                root.TryGetProperty("size", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetInt32(out int stored) && stored == size &&
                matches(root);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>创建禁用重定向和 Cookie 的独占处理器，避免把凭证或文件发送给其他目标。</summary>
    /// <returns>供当前传输器管理的生产处理器。</returns>
    internal static HttpClientHandler CreateHandler()
    {
        if (OperatingSystem.IsBrowser()) throw new PlatformNotSupportedException("请通过服务端或桌面宿主上传到云盘。");
        return new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
    }

    /// <summary>释放 HTTP 客户端及独占处理器。宿主应在本批上传全部完成后释放实例。</summary>
    public void Dispose() => _client.Dispose();
}

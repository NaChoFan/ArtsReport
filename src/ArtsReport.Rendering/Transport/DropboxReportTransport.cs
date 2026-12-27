using System.Net;
using System.Text.Json;

namespace ArtsReport.Rendering.Transport;

/// <summary>
/// 将渲染结果作为新文件上传至 Dropbox。仅使用宿主传入的完整目标路径和短期令牌，不读取模板或扩展请求头。
/// </summary>
public sealed class DropboxReportTransport : IReportTransport, IDisposable
{
    private static readonly Uri UploadUri = new("https://content.dropboxapi.com/2/files/upload");
    private const int MaxUploadBytes = 150 * 1024 * 1024;
    private readonly CloudUploadClient _client;

    /// <summary>创建供桌面或服务端宿主注册的 Dropbox 传输器。</summary>
    /// <param name="getAccessToken">逐次提供具有 files.content.write 权限的访问令牌，不含 Bearer 前缀。授权与续期由宿主管理。</param>
    /// <exception cref="ArgumentNullException">未提供获取令牌的委托。</exception>
    /// <exception cref="PlatformNotSupportedException">浏览器不支持此传输器。</exception>
    public DropboxReportTransport(Func<CancellationToken, ValueTask<string>> getAccessToken)
        : this(getAccessToken, null)
    {
    }

    /// <summary>允许离线测试替换传输层。公开入口固定使用禁止跳转的独占处理器。</summary>
    /// <param name="getAccessToken">宿主提供的取令牌回调。</param>
    /// <param name="handler">由本实例负责释放的离线处理器，空值表示创建生产处理器。</param>
    internal DropboxReportTransport(Func<CancellationToken, ValueTask<string>> getAccessToken, HttpMessageHandler? handler)
    {
        _client = new CloudUploadClient(getAccessToken, handler);
    }

    /// <inheritdoc />
    public string Name => "Dropbox";

    /// <summary>将原始报表字节上传至宿主指定的 Dropbox 路径。发生重名、跳转或结果不明确时均停止。</summary>
    /// <param name="renderResult">最大 150 MiB 的渲染结果。</param>
    /// <param name="context">仅使用 Target。宿主须指定以斜杠开头且包含文件名的完整远端路径。</param>
    /// <param name="cancellationToken">取消取令牌和上传的信号，取消无法撤回远端已提交的文件。</param>
    /// <returns>经回执校验的目标路径、字节数及本地完成时间。</returns>
    /// <exception cref="ReportRenderingException">目标或内容大小超出限制、凭证无效、请求失败或无法确认上传结果。</exception>
    /// <exception cref="OperationCanceledException">调用方取消上传。</exception>
    public async Task<ReportTransportResult> SendAsync(RenderResult renderResult, ReportTransportContext context,
        CancellationToken cancellationToken = default)
    {
        string path = CloudUploadClient.Validate(renderResult, context, MaxUploadBytes, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, UploadUri);
        string arguments = "{\"path\":\"" + JsonEncodedText.Encode(path) +
            "\",\"mode\":\"add\",\"autorename\":false,\"strict_conflict\":true,\"mute\":true}";
        request.Headers.Add("Dropbox-API-Arg", arguments);
        return await _client.SendAsync(Name, request, path, renderResult.Content, HttpStatusCode.OK,
            root => (root.TryGetProperty("path_display", out var target) || root.TryGetProperty("path_lower", out target)) &&
                target.ValueKind == JsonValueKind.String && string.Equals(target.GetString(), path, StringComparison.OrdinalIgnoreCase),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>释放 HTTP 客户端及独占处理器。宿主应在本批上传全部完成后释放实例。</summary>
    public void Dispose() => _client.Dispose();
}

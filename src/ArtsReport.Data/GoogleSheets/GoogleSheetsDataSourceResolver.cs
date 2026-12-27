using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data.GoogleSheets;

/// <summary>通过固定的 Google Sheets Values API 以 GET 读取宿主批准的区域，不使用模板 URL、连接信息和请求头。</summary>
public sealed class GoogleSheetsDataSourceResolver : IReportDataSourceResolver, IDisposable
{
    private readonly Func<CancellationToken, ValueTask<string>> _getAccessToken;
    private readonly Dictionary<string, GoogleSheetsRange> _ranges = new(StringComparer.Ordinal);
    private readonly HttpClient _client;

    /// <summary>为一组受控 REST 数据源创建独立的只读解析器。凭证按请求向宿主获取，不存入模板。</summary>
    /// <param name="getAccessToken">返回当前调用者的有效 OAuth 访问令牌，不带 Bearer 前缀。宿主负责授权和续期。</param>
    /// <param name="ranges">允许访问的工作表区域，按模板数据源名称唯一映射。</param>
    /// <exception cref="ArgumentException">宿主回调或区域为空，或者数据源名称重复。</exception>
    /// <exception cref="PlatformNotSupportedException">浏览器中不能保证宿主令牌的保密性或控制重定向。</exception>
    public GoogleSheetsDataSourceResolver(Func<CancellationToken, ValueTask<string>> getAccessToken,
        params GoogleSheetsRange[] ranges)
        : this(getAccessToken, null, ranges)
    {
    }

    /// <summary>使用内部可替换的处理器执行离线测试。公开入口只能使用关闭自动跳转的专用处理器。</summary>
    /// <param name="getAccessToken">宿主提供的短期凭证委托。</param>
    /// <param name="handler">专供测试的离线传输层。为空时创建固定配置的生产处理器。</param>
    /// <param name="ranges">本实例允许访问的区域集合。</param>
    /// <exception cref="ArgumentException">缺少绑定或名称忽略大小写后重复。</exception>
    internal GoogleSheetsDataSourceResolver(Func<CancellationToken, ValueTask<string>> getAccessToken,
        HttpMessageHandler? handler, params GoogleSheetsRange[] ranges)
    {
        ArgumentNullException.ThrowIfNull(getAccessToken);
        ArgumentNullException.ThrowIfNull(ranges);
        if (ranges.Length == 0) throw new ArgumentException("请至少授权一个工作表区域。", nameof(ranges));
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var range in ranges)
        {
            ArgumentNullException.ThrowIfNull(range);
            if (!names.Add(range.SourceName)) throw new ArgumentException("工作表数据源名称不能重复。", nameof(ranges));
            _ranges.Add(range.SourceName, range);
        }

        _getAccessToken = getAccessToken;
        _client = new HttpClient(handler ?? CreateHandler())
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 4 * 1024 * 1024,
        };
    }

    /// <summary>接管该服务实例中全部 REST 数据源，未知名称也不能回退至模板请求。</summary>
    /// <param name="dataSource">待判定的数据源定义。</param>
    /// <returns>REST 数据源返回真，具体范围在调用前核对。</returns>
    public bool CanResolve(ReportDataSource dataSource) => dataSource.Kind == ReportDataSourceKind.Rest;

    /// <summary>只读取已登记区域。忽略通用 HTTP 客户端、模板参数和基础地址，拒绝附带任何请求配置的定义。</summary>
    /// <param name="dataSource">宿主授权的 REST 数据源引用。</param>
    /// <param name="options">统一数据服务的运行设置，不提供此处的凭证、地址或参数。</param>
    /// <param name="cancellationToken">控制取令牌、HTTP 请求、正文读取及逐行映射的取消令牌。</param>
    /// <returns>以首行或宿主指定列名映射的报表数据表。</returns>
    /// <exception cref="ReportDataSourceException">模板试图指定地址、凭证无效、服务返回错误、响应越界或格式有误。</exception>
    /// <exception cref="OperationCanceledException">宿主取消了本次请求。</exception>
    public async Task<ReportDataTable> ResolveAsync(ReportDataSource dataSource, ReportDataResolveOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!dataSource.Enabled || !CanResolve(dataSource) || !_ranges.TryGetValue(dataSource.Name, out var range) ||
            !string.IsNullOrEmpty(dataSource.Source) || !string.IsNullOrEmpty(dataSource.Query) ||
            !string.IsNullOrEmpty(dataSource.ConnectionName) || dataSource.Parameters.Count != 0)
            throw new ReportDataSourceException("Google Sheets 只接受宿主已登记且不附带请求配置的 REST 数据源。");

        string token;
        try
        {
            token = await _getAccessToken(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 凭证提供程序的异常可能带有访问令牌、刷新令牌或用户信息。
            cancellationToken.ThrowIfCancellationRequested();
            throw new ReportDataSourceException("宿主未能提供 Google Sheets 访问令牌。");
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(token) || token.Length > 8192 ||
            token.Any(c => !char.IsAsciiLetterOrDigit(c) && !"-._~+/=".Contains(c)))
            throw new ReportDataSourceException("Google Sheets 访问令牌格式无效。");

        using var request = new HttpRequestMessage(HttpMethod.Get, range.RequestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            // 限制缓冲正文总量，所有跳转和错误都在读取 JSON 前拒绝，不记录响应正文或 Location。
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.StatusCode != HttpStatusCode.OK)
                throw new ReportDataSourceException($"Google Sheets 请求失败，HTTP 状态码 {(int)response.StatusCode}。");
            if (response.RequestMessage?.RequestUri != range.RequestUri ||
                !string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
                throw new ReportDataSourceException("Google Sheets 响应地址或媒体类型不符合请求约定。");

            byte[] payload = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return GoogleSheetsValues.Read(range, payload, cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ReportDataSourceException("Google Sheets 请求超时、网络异常、响应过大或 JSON 格式无效。");
        }
    }

    /// <summary>创建禁止自动跳转和自动 Cookie 的专用处理器。只允许服务端运行，避免浏览器自行跟随重定向。</summary>
    /// <returns>由当前解析器独占并随其释放的 HTTP 处理器。</returns>
    /// <exception cref="PlatformNotSupportedException">当前运行在浏览器中。</exception>
    internal static HttpClientHandler CreateHandler()
    {
        if (OperatingSystem.IsBrowser()) throw new PlatformNotSupportedException("请通过服务端宿主读取 Google Sheets。");
        return new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
    }

    /// <summary>释放本实例的 HTTP 客户端和专用处理器。宿主不再执行本批区域请求后调用。</summary>
    public void Dispose() => _client.Dispose();
}

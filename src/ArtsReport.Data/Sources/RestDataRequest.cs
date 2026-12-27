namespace ArtsReport.Data;

/// <summary>
/// 表示 REST 数据源待发送的 HTTP 请求描述，供宿主受控网络回调或 HTTP 客户端执行。
/// </summary>
public sealed class RestDataRequest
{
    /// <summary>
    /// 获取或设置目标请求地址（已完成参数占位符替换与查询参数拼接）。
    /// </summary>
    public required Uri RequestUri { get; init; }

    /// <summary>
    /// 获取或设置 HTTP 方法，例如 GET 或 POST。
    /// </summary>
    public string Method { get; init; } = "GET";

    /// <summary>
    /// 获取请求头集合。
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取或设置可选请求正文（通常用于 POST/PUT 查询）。
    /// </summary>
    public string? Body { get; init; }

    /// <summary>
    /// 获取或设置可选请求超时时间（秒）；为空表示使用客户端默认超时。
    /// </summary>
    public int? TimeoutSeconds { get; init; }
}

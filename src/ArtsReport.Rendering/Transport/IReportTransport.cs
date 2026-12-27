namespace ArtsReport.Rendering.Transport;

/// <summary>
/// 定义报表导出结果传输插件契约，对标 FastReport 2027.1 Transport 传输管线。
/// </summary>
public interface IReportTransport
{
    /// <summary>获取传输器唯一名称（例如 FileSystem、Webhook、Email）。</summary>
    string Name { get; }

    /// <summary>
    /// 将已渲染的报表输出异步发送到目标介质。
    /// </summary>
    /// <param name="renderResult">已渲染完成的报表产物。</param>
    /// <param name="context">本次传输上下文与目标参数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含发送目标与字节数的传输回执。</returns>
    Task<ReportTransportResult> SendAsync(RenderResult renderResult, ReportTransportContext context, CancellationToken cancellationToken = default);
}

/// <summary>
/// 表示单次报表传输上下文参数。
/// </summary>
public sealed class ReportTransportContext
{
    /// <summary>获取或设置目标文件名（例如 report.pdf）。</summary>
    public string FileName { get; set; } = "report.bin";

    /// <summary>获取或设置目标路径、目录、Webhook 地址或对象键。</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>获取或设置收件人地址（用于邮件传输，多收件人可用分号分隔）。</summary>
    public string? Recipient { get; set; }

    /// <summary>获取或设置传输主题或标题。</summary>
    public string? Subject { get; set; }

    /// <summary>获取或设置附加正文说明。</summary>
    public string? Body { get; set; }

    /// <summary>获取扩展元数据集合（例如自定义 HTTP 头或标签）。</summary>
    public Dictionary<string, string> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// 表示报表传输完成后的不可变结果回执。
/// </summary>
/// <param name="TransportName">执行本次发送的传输器名称。</param>
/// <param name="Destination">实际送达目标描述。</param>
/// <param name="BytesSent">已发送的字节数。</param>
/// <param name="SentAtUtc">完成发送的 UTC 时间。</param>
public sealed record ReportTransportResult(string TransportName, string Destination, long BytesSent, DateTimeOffset SentAtUtc);

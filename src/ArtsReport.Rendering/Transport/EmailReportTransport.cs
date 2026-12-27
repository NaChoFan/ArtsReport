namespace ArtsReport.Rendering.Transport;

/// <summary>
/// 表示待发送的报表附件邮件内容，供宿主 SMTP 或云邮件适配器投递。
/// </summary>
public sealed class ReportEmailMessage
{
    /// <summary>获取收件人地址列表。</summary>
    public required IReadOnlyList<string> Recipients { get; init; }

    /// <summary>获取邮件主题。</summary>
    public required string Subject { get; init; }

    /// <summary>获取邮件正文。</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>获取附件文件名。</summary>
    public required string AttachmentFileName { get; init; }

    /// <summary>获取附件 MIME 类型。</summary>
    public required string AttachmentContentType { get; init; }

    /// <summary>获取附件二进制内容。</summary>
    public required byte[] AttachmentContent { get; init; }
}

/// <summary>
/// 提供电子邮件附件报表传输能力，通过宿主提供的发送委托解耦具体 SMTP 或云邮件服务商。
/// </summary>
public sealed class EmailReportTransport : IReportTransport
{
    private readonly Func<ReportEmailMessage, CancellationToken, Task> _sendEmail;

    /// <summary>
    /// 初始化 <see cref="EmailReportTransport"/> 类的新实例。
    /// </summary>
    /// <param name="sendEmail">宿主提供的异步邮件投递委托。</param>
    public EmailReportTransport(Func<ReportEmailMessage, CancellationToken, Task> sendEmail)
    {
        ArgumentNullException.ThrowIfNull(sendEmail);
        _sendEmail = sendEmail;
    }

    /// <inheritdoc />
    public string Name => "Email";

    /// <inheritdoc />
    public async Task<ReportTransportResult> SendAsync(RenderResult renderResult, ReportTransportContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderResult);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        string recipientSource = !string.IsNullOrWhiteSpace(context.Recipient) ? context.Recipient : context.Target;
        string[] recipients = (recipientSource ?? string.Empty)
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (recipients.Length == 0 || recipients.Any(address => !address.Contains('@', StringComparison.Ordinal)))
        {
            throw new ReportRenderingException("邮件传输必须指定至少一个有效的收件人邮箱地址。");
        }

        ReportEmailMessage message = new()
        {
            Recipients = recipients,
            Subject = string.IsNullOrWhiteSpace(context.Subject) ? $"报表附件：{context.FileName}" : context.Subject,
            Body = context.Body ?? string.Empty,
            AttachmentFileName = Path.GetFileName(context.FileName),
            AttachmentContentType = renderResult.ContentType,
            AttachmentContent = renderResult.Content,
        };

        await _sendEmail(message, cancellationToken).ConfigureAwait(false);
        return new ReportTransportResult(Name, string.Join("; ", recipients), renderResult.Content.Length, DateTimeOffset.UtcNow);
    }
}

/// <summary>
/// 提供报表传输插件的统一注册与按名称调度服务。
/// </summary>
public sealed class ReportTransportService
{
    private readonly Dictionary<string, IReportTransport> _transports = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 初始化 <see cref="ReportTransportService"/> 类的新实例。
    /// </summary>
    /// <param name="transports">要注册的传输器集合。</param>
    public ReportTransportService(IEnumerable<IReportTransport> transports)
    {
        ArgumentNullException.ThrowIfNull(transports);
        foreach (IReportTransport transport in transports)
        {
            ArgumentNullException.ThrowIfNull(transport);
            if (string.IsNullOrWhiteSpace(transport.Name))
            {
                throw new ArgumentException("传输器名称不能为空。", nameof(transports));
            }

            _transports[transport.Name] = transport;
        }
    }

    /// <summary>获取已注册传输器名称列表。</summary>
    public IReadOnlyCollection<string> RegisteredNames => _transports.Keys;

    /// <summary>
    /// 使用指定名称的传输器发送渲染结果。
    /// </summary>
    public Task<ReportTransportResult> SendAsync(
        string transportName,
        RenderResult renderResult,
        ReportTransportContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transportName);
        if (!_transports.TryGetValue(transportName, out IReportTransport? transport))
        {
            throw new ReportRenderingException($"未注册名为 {transportName} 的报表传输器。");
        }

        return transport.SendAsync(renderResult, context, cancellationToken);
    }
}

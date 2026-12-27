namespace ArtsReport.Server;

/// <summary>
/// 表示应用层报表处理异常；保留历史Server名称，错误码由宿主映射为HTTP或C ABI结果。
/// </summary>
public sealed class ServerReportException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ServerReportException"/> 类的新实例。
    /// </summary>
    /// <param name="message">异常消息。</param>
    public ServerReportException(string message)
        : this("REPORT_REQUEST_INVALID", message)
    {
    }

    /// <summary>
    /// 初始化 <see cref="ServerReportException"/> 类的新实例。
    /// </summary>
    /// <param name="code">错误码。</param>
    /// <param name="message">异常消息。</param>
    public ServerReportException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>
    /// 初始化 <see cref="ServerReportException"/> 类的新实例。
    /// </summary>
    /// <param name="code">错误码。</param>
    /// <param name="message">异常消息。</param>
    /// <param name="innerException">内部异常。</param>
    public ServerReportException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>
    /// 获取服务端报表错误码。
    /// </summary>
    public string Code { get; }
}

namespace ArtsReport.Data;

/// <summary>
/// 表示报表数据源解析过程中发生的错误。
/// </summary>
public sealed class ReportDataSourceException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ReportDataSourceException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public ReportDataSourceException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportDataSourceException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">导致当前错误的内部异常。</param>
    public ReportDataSourceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

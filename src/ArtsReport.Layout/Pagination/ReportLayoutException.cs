namespace ArtsReport.Layout;

/// <summary>
/// 表示报表布局过程中发生的错误。
/// </summary>
public sealed class ReportLayoutException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ReportLayoutException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public ReportLayoutException(string message)
        : base(message)
    {
    }

    /// <summary>创建保留底层测量或平台错误的布局异常。</summary>
    /// <param name="message">中文错误说明。</param>
    /// <param name="innerException">原始平台异常。</param>
    public ReportLayoutException(string message, Exception innerException) : base(message, innerException) { }
}

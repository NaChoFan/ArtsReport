namespace ArtsReport.Scripting;

/// <summary>
/// 表示报表脚本执行过程中发生的错误。
/// </summary>
public sealed class ReportScriptException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ReportScriptException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public ReportScriptException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportScriptException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">导致当前错误的内部异常。</param>
    public ReportScriptException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

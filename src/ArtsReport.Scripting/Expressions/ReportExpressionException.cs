namespace ArtsReport.Scripting;

/// <summary>
/// 表示报表表达式求值过程中发生的错误。
/// </summary>
public sealed class ReportExpressionException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ReportExpressionException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public ReportExpressionException(string message)
        : base(message)
    {
    }
}

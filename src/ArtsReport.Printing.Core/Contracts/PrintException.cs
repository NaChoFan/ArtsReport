namespace ArtsReport.Printing.Core;

/// <summary>
/// 表示打印过程中发生的错误。
/// </summary>
public sealed class PrintException : Exception
{
    /// <summary>
    /// 初始化 <see cref="PrintException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public PrintException(string message)
        : base(message)
    {
    }

    /// <summary>在打印故障上补充已提交的联次等上下文，保留后端的原始异常供调用方排查。</summary>
    /// <param name="message">包含本批次提交状态和下一步操作的中文说明。</param>
    /// <param name="innerException">导致提交中断的原始异常。</param>
    public PrintException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

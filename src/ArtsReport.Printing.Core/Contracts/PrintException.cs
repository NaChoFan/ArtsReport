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
}

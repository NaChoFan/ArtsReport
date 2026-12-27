namespace ArtsReport.Rendering;

/// <summary>
/// 表示报表渲染过程中发生的错误。
/// </summary>
public sealed class ReportRenderingException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ReportRenderingException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public ReportRenderingException(string message)
        : base(message)
    {
    }
}

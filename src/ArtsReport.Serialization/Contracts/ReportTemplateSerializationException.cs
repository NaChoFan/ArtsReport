namespace ArtsReport.Serialization;

/// <summary>
/// 表示报表模板序列化或反序列化过程中发生的错误。
/// </summary>
public sealed class ReportTemplateSerializationException : Exception
{
    /// <summary>
    /// 初始化 <see cref="ReportTemplateSerializationException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    public ReportTemplateSerializationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportTemplateSerializationException"/> 类的新实例。
    /// </summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">导致当前错误的内部异常。</param>
    public ReportTemplateSerializationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

namespace ArtsReport.Rendering;

/// <summary>
/// 表示报表渲染结果。
/// </summary>
public sealed class RenderResult
{
    /// <summary>
    /// 初始化 <see cref="RenderResult"/> 类的新实例。
    /// </summary>
    /// <param name="format">渲染输出格式。</param>
    /// <param name="contentType">内容类型。</param>
    /// <param name="content">输出内容。</param>
    public RenderResult(RenderFormat format, string contentType, byte[] content)
    {
        Format = format;
        ContentType = contentType;
        Content = content;
    }

    /// <summary>
    /// 获取渲染输出格式。
    /// </summary>
    public RenderFormat Format { get; }

    /// <summary>
    /// 获取内容类型。
    /// </summary>
    public string ContentType { get; }

    /// <summary>
    /// 获取输出内容。
    /// </summary>
    public byte[] Content { get; }
}

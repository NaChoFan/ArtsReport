namespace ArtsReport.Server;

/// <summary>
/// 表示宿主无关的报表渲染结果；保留历史Server名称以兼容调用方。
/// </summary>
public sealed class ServerReportRenderResult
{
    /// <summary>
    /// 初始化 <see cref="ServerReportRenderResult"/> 类的新实例。
    /// </summary>
    /// <param name="content">渲染内容。</param>
    /// <param name="contentType">内容类型。</param>
    /// <param name="fileName">建议文件名。</param>
    public ServerReportRenderResult(byte[] content, string contentType, string fileName)
    {
        Content = content;
        ContentType = contentType;
        FileName = fileName;
    }

    /// <summary>
    /// 获取渲染内容。
    /// </summary>
    public byte[] Content { get; }

    /// <summary>
    /// 获取内容类型。
    /// </summary>
    public string ContentType { get; }

    /// <summary>
    /// 获取建议文件名。
    /// </summary>
    public string FileName { get; }
}

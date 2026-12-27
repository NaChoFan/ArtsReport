namespace ArtsReport.Viewer.Web;

/// <summary>
/// 表示 Web 报表预览结果。
/// </summary>
public sealed class WebReportPreviewResult
{
    /// <summary>
    /// 初始化 <see cref="WebReportPreviewResult"/> 类的新实例。
    /// </summary>
    /// <param name="html">HTML 预览内容。</param>
    public WebReportPreviewResult(string html)
        : this(html, 0, 0)
    {
    }

    /// <summary>
    /// 初始化包含页数与大纲统计信息的 <see cref="WebReportPreviewResult"/> 类的新实例。
    /// </summary>
    /// <param name="html">HTML 预览内容。</param>
    /// <param name="pageCount">布局物理页数。</param>
    /// <param name="outlineCount">顶层大纲节点数量。</param>
    public WebReportPreviewResult(string html, int pageCount, int outlineCount)
    {
        Html = html;
        PageCount = Math.Max(0, pageCount);
        OutlineCount = Math.Max(0, outlineCount);
    }

    /// <summary>
    /// 获取 HTML 预览内容。
    /// </summary>
    public string Html { get; }

    /// <summary>获取本次预览生成的总物理页数。</summary>
    public int PageCount { get; }

    /// <summary>获取本次预览生成的顶层大纲节点数量。</summary>
    public int OutlineCount { get; }
}

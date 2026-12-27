using ArtsReport.Layout.Output;

namespace ArtsReport.Layout;

/// <summary>
/// 表示完成分页后的报表布局文档。
/// </summary>
public sealed class ReportLayoutDocument
{
    /// <summary>
    /// 获取或设置布局页面集合。
    /// </summary>
    public List<ReportLayoutPage> Pages { get; set; } = [];

    /// <summary>
    /// 获取或设置报表大纲目录树，供 PDF 书签大纲和 Web 交互查看器目录导航使用。
    /// </summary>
    public List<LayoutOutlineNode> Outlines { get; set; } = [];

    /// <summary>按输出用途选取页面内容和大纲，只读视图可能与当前快照共享未变部分，不得就地修改。</summary>
    /// <param name="purpose">预览、导出或打印。筛选不会重新执行脚本、查询数据或改变分页。</param>
    /// <param name="cancellationToken">遍历布局树时用于取消操作的令牌。</param>
    /// <returns>按原始坐标绘制的文档视图，未发生裁剪时返回当前实例。</returns>
    /// <exception cref="ArgumentOutOfRangeException">输出用途未定义。</exception>
    /// <exception cref="OperationCanceledException">调用方请求取消。</exception>
    public ReportLayoutDocument ForOutput(RenderPurpose purpose, CancellationToken cancellationToken = default)
        => ForOutput(purpose, cancellationToken, false);

    /// <summary>按用途筛选准备结果，可为 PDF 表单收集保留待签名位置。预览、普通绘制及打印均不显示占位符。</summary>
    /// <param name="purpose">原始输出用途。</param>
    /// <param name="cancellationToken">遍历时的取消令牌。</param>
    /// <param name="includeSignatureFields">仅当导出器能创建签名域时开启，仍遵循父子导出条件。</param>
    /// <returns>筛选后的准备页只读视图。</returns>
    public ReportLayoutDocument ForOutput(RenderPurpose purpose, CancellationToken cancellationToken, bool includeSignatureFields)
        => new LayoutOutputFilter(purpose, cancellationToken, includeSignatureFields).Select(this);
}

namespace ArtsReport.Rendering;

/// <summary>
/// 定义报表渲染器。
/// </summary>
public interface IReportRenderer
{
    /// <summary>
    /// 获取渲染器支持的输出格式。
    /// </summary>
    RenderFormat Format { get; }

    /// <summary>
    /// 渲染报表布局文档。
    /// </summary>
    /// <param name="context">渲染上下文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>渲染结果。</returns>
    Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default);
}

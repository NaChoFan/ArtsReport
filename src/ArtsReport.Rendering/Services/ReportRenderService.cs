namespace ArtsReport.Rendering;

/// <summary>
/// 提供报表渲染的统一入口。
/// </summary>
public sealed class ReportRenderService
{
    private readonly IReadOnlyList<IReportRenderer> _renderers;

    /// <summary>
    /// 初始化 <see cref="ReportRenderService"/> 类的新实例。
    /// </summary>
    /// <param name="renderers">报表渲染器集合。</param>
    public ReportRenderService(IEnumerable<IReportRenderer> renderers)
    {
        _renderers = renderers.ToArray();

        if (_renderers.Count == 0)
        {
            throw new ArgumentException("至少需要注册一个报表渲染器。", nameof(renderers));
        }
    }

    /// <summary>
    /// 使用指定格式渲染报表。
    /// </summary>
    /// <param name="context">渲染上下文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>渲染结果。</returns>
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        IReportRenderer renderer = _renderers.FirstOrDefault(candidate => candidate.Format == context.Format)
            ?? throw new ReportRenderingException($"当前未注册 {context.Format} 报表渲染器。");

        return renderer.RenderAsync(context, cancellationToken);
    }
}

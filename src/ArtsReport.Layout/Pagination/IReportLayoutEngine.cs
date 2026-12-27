using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 定义报表布局引擎。
/// </summary>
public interface IReportLayoutEngine
{
    /// <summary>
    /// 对报表文档进行布局分页。
    /// </summary>
    /// <param name="report">报表文档。</param>
    /// <param name="options">布局选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>分页后的布局文档。</returns>
    Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, ReportLayoutOptions options, CancellationToken cancellationToken = default);
}

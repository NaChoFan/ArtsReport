using ArtsReport.Layout;

namespace ArtsReport.Integration;

/// <summary>支持原位替换预览的可选宿主能力，不破坏旧窗口接口；由宿主负责UI调度和页面图像资源。</summary>
public interface IRefreshableReportWindowService : IPreparedReportWindowService
{
    /// <summary>把该报表已打开的预览替换为本次布局；无活动预览时不新开窗口。不得再次Prepare、查数据或启动打印；失败须抛出，不回退普通Show。</summary>
    /// <param name="report">本次报表，允许渲染传入布局，不允许重入准备或刷新。</param>
    /// <param name="layout">本次成功生成的完整新布局，不追加旧页。</param>
    /// <param name="cancellationToken">合作取消；完成前检查，成功返回表示已有预览替换完成。</param>
    Task RefreshPreparedAsync(Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default);
}

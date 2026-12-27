using ArtsReport.Layout;

namespace ArtsReport.Integration;

/// <summary>可消费已准备布局的窗口适配器；作为可选扩展，不破坏现有IReportWindowService实现。</summary>
public interface IPreparedReportWindowService : IReportWindowService
{
    /// <summary>在UI线程显示传入的准备布局，不能自行Prepare或重新读取业务数据；宿主负责窗口生命周期。</summary>
    Task ShowPreparedAsync(Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default);
}

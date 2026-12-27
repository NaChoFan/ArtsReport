namespace ArtsReport.Integration;

/// <summary>宿主 UI 的窗口适配器，报表引擎不依赖具体桌面框架。</summary>
public interface IReportWindowService
{
    /// <summary>显示原生预览，由宿主管理窗口和图像生命周期。</summary>
    Task ShowAsync(Report report, CancellationToken cancellationToken = default);
    /// <summary>显示现有 WASM 设计器，确认后将模板写回报表。</summary>
    Task DesignAsync(Report report, CancellationToken cancellationToken = default);
}

using ArtsReport.WinForms.Views;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Desktop.Shared.Preview;

namespace ArtsReport.WinForms.Services;

// 每个Report自带的产品服务；不依赖Demo或要求业务方持有窗口/适配器。
internal sealed class ReportWindowService : IRefreshableReportWindowService
{
    private readonly PreviewRegistry _previews = new();
    public async Task ShowAsync(Integration.Report report, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); RequireUiThread();
        ReportLayoutDocument pages = report.PreparedPages ?? await report.PrepareAsync(cancellationToken);
        await ShowPreparedAsync(report, pages, cancellationToken);
    }

    public async Task ShowPreparedAsync(Integration.Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); RequireUiThread();
        using NativePreviewForm window = new(report, layout, cancellationToken);
        using var tracking = _previews.Register(report, window, SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());
        window.FormClosed += (_, _) => tracking.Dispose();
        using var registration = cancellationToken.Register(window.RequestCancellation);
        cancellationToken.ThrowIfCancellationRequested();
        window.ShowDialog(Form.ActiveForm);
        // 关窗不能提前释放Report，必须等迟到渲染回调结束并回收其图像。
        await window.Rendering;
        cancellationToken.ThrowIfCancellationRequested();
        if (window.Failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(window.Failure).Throw();
    }

    /// <summary>把完整布局派发给已有窗口；没有活动窗口时直接完成，不创建任何UI。</summary>
    public Task RefreshPreparedAsync(Integration.Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
        => _previews.RefreshAsync(report, layout, cancellationToken);

    public async Task DesignAsync(Integration.Report report, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); RequireUiThread();
        using DesignerForm window = new(report, cancellationToken);
        using var registration = cancellationToken.Register(window.RequestCancellation);
        cancellationToken.ThrowIfCancellationRequested();
        window.ShowDialog(Form.ActiveForm);
        // 初始化/回写可能仍在异步等待WebView；全部结束后才允许调用方释放Report。
        await window.Completion;
        cancellationToken.ThrowIfCancellationRequested();
        if (window.Failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(window.Failure).Throw();
    }

    private static void RequireUiThread()
    {
        if (!System.Windows.Forms.Application.MessageLoop || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("请在WinForms应用的UI线程按钮事件中调用产品预览；构造和后台导出不要求窗口。");
    }
}

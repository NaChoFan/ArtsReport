using ArtsReport.Avalonia.Hosting;
using ArtsReport.Avalonia.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ArtsReport.Avalonia.Preview;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Desktop.Runtime.Preview;
using ArtsReport.Desktop.Shared.Preview;
using EngineReport=ArtsReport.Integration.Report;
namespace ArtsReport.Avalonia.Services;
internal sealed class ReportWindowService:IRefreshableReportWindowService
{
    private readonly PreviewRegistry _previews=new();
    /// <summary>由原生同步入口在本次调用期间绑定，普通托管调用继续使用 Avalonia 主窗口。</summary>
    internal NativeDialogOwner? NativeOwner { get; set; }

    /// <summary>要求在界面线程调用。仅原生会话允许没有托管主窗口。</summary>
    /// <param name="token">窗口创建前的取消信号。</param>
    /// <returns>托管所有者，原生会话由原生窗口服务保持所有权并返回空。</returns>
    private Window? RequireUi(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("请在 Avalonia 界面线程打开报表窗口。");
        if (NativeOwner is not null) return null;
        if (global::Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            throw new InvalidOperationException("请在Avalonia桌面应用UI线程按钮中await产品报表窗口。");
        return desktop.MainWindow ?? throw new InvalidOperationException("请先显示Avalonia应用主窗口。");
    }

    /// <summary>两种调用共用同一个产品视图，仅根据所有者类型选择模态窗口机制。</summary>
    /// <param name="window">即将打开的产品窗口。</param>
    /// <param name="owner">托管主窗口，原生调用时为空。</param>
    /// <returns>窗口已关闭的完成信号。</returns>
    private Task ShowDialogAsync(Window window, Window? owner) =>
        NativeOwner is { } native ? native.ShowAsync(window) : window.ShowDialog(owner!);

    /// <inheritdoc/>
    public Task ShowAsync(EngineReport report, CancellationToken cancellationToken = default)
        => ShowPreviewAsync(report, null, cancellationToken);

    /// <inheritdoc/>
    public Task ShowPreparedAsync(EngineReport report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
        => ShowPreviewAsync(report, layout, cancellationToken);

    /// <summary>在当前 Avalonia 桌面会话显示准备页，关闭时等待窗口交互和所有在途刷新结束。</summary>
    /// <param name="report">由宿主持有并提供输出策略的报表。</param>
    /// <param name="layout">宿主已选择的准备结果，普通预览为空。</param>
    /// <param name="cancellationToken">取消初始绘制或关闭已打开的窗口。</param>
    /// <returns>报表可安全复用或释放时完成的任务。</returns>
    /// <exception cref="InvalidOperationException">调用线程或桌面主窗口不满足显示要求。</exception>
    private async Task ShowPreviewAsync(EngineReport report, ReportLayoutDocument? layout, CancellationToken cancellationToken)
    {
        Window? owner = RequireUi(cancellationToken);
        PreviewWindow window = new();
        using PreviewModel model = new(report, window.SelectExportPathAsync, window.ConfirmPrintAsync, cancellationToken,
            window.SelectPrinterAsync);
        window.DataContext = model;
        using PreviewSession session = new(cancellationToken, model.ReplaceAsync);
        using var tracking = _previews.Register(report, session, SynchronizationContext.Current ?? new UiContext());
        window.Opened += (_, _) => session.StartInitialLoad(report, layout, window.Close);
        window.Closed += (_, _) =>
        {
            tracking.Dispose();
            session.Close();
            window.DataContext = null;
            model.Close();
        };
        try
        {
            using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
            {
                if (!session.IsClosed) window.Close();
            }));
            cancellationToken.ThrowIfCancellationRequested();
            await ShowDialogAsync(window, owner);
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            tracking.Dispose();
            session.Close();
            model.Close();
            await model.PendingOperation;
            await session.DrainAsync();
        }
    }
    public Task RefreshPreparedAsync(EngineReport report,ReportLayoutDocument layout,CancellationToken cancellationToken=default)
        =>_previews.RefreshAsync(report,layout,cancellationToken);
    public async Task DesignAsync(EngineReport report,CancellationToken cancellationToken=default)
    {
        Window? owner = RequireUi(cancellationToken);
        DesignerWindow window=new(report,()=>{},cancellationToken);
        try
        {
            using var registration=cancellationToken.Register(window.RequestCancellation);
            cancellationToken.ThrowIfCancellationRequested();await ShowDialogAsync(window, owner);await window.Completion;cancellationToken.ThrowIfCancellationRequested();
            if(window.Failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(window.Failure).Throw();
        }
        finally{await window.DisposeSessionAsync();}
    }
}

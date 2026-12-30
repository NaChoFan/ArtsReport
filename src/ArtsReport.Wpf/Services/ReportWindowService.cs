using ArtsReport.Wpf.Views;
using System.Windows;
using System.Windows.Threading;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Desktop.Runtime.Preview;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Wpf.Preview;
using EngineReport=ArtsReport.Integration.Report;
using LegacyResources=global::FastReport.Utils.Res;
namespace ArtsReport.Wpf.Services;
internal sealed class ReportWindowService:IRefreshableReportWindowService
{
    private readonly PreviewRegistry _previews=new();
    private Dispatcher? _dispatcher;
    internal event Action? WindowOpened;
    internal int DesignSaveVersion{get;private set;}
    /// <summary>仅旧同步入口提供打印设置。原生异步入口沿用自己的窗口与交互策略。</summary>
    internal global::FastReport.PrintSettings? LegacyPrintSettings { get; set; }
    /// <summary>原生 WPF 未注入自定义打印服务时，允许用户显式打开 Windows 打印对话框。</summary>
    internal bool UseWindowsPrintDialog { get; init; }

    /// <summary>保留模态所有权。零尺寸或透明的跨进程代理窗口可能位于屏幕外，此时按工作区居中。</summary>
    /// <param name="window">即将显示的预览或设计窗口。</param>
    /// <param name="owner">宿主当前主窗口，不可见时不建立所有权。</param>
    private static void SetOwner(Window window, Window? owner)
    {
        if (owner is { IsVisible: true }) window.Owner = owner;
        if (window.Owner is null || window.Owner.Opacity == 0 || window.Owner.ActualWidth == 0 || window.Owner.ActualHeight == 0)
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }
    private static Dispatcher RequireUi(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var dispatcher=System.Windows.Application.Current?.Dispatcher;
        if(dispatcher is null||!dispatcher.CheckAccess())throw new InvalidOperationException("请在WPF应用UI线程的按钮中await报表窗口调用。");
        return dispatcher;
    }
    /// <inheritdoc/>
    public Task ShowAsync(EngineReport report, CancellationToken cancellationToken = default)
        => ShowPreviewAsync(report, null, cancellationToken);

    /// <inheritdoc/>
    public Task ShowPreparedAsync(EngineReport report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
        => ShowPreviewAsync(report, layout, cancellationToken);

    /// <summary>先显示可关闭的窗口，首屏成功后再向原生宿主发送就绪通知。</summary>
    /// <param name="report">预览报表。</param>
    /// <param name="layout">宿主已选择的准备结果，普通预览为空。</param>
    /// <param name="cancellationToken">关闭窗口和中止准备的令牌。</param>
    /// <returns>窗口关闭且全部资源都可由宿主释放时完成的任务。</returns>
    private async Task ShowPreviewAsync(EngineReport report, ReportLayoutDocument? layout, CancellationToken cancellationToken)
    {
        _dispatcher=RequireUi(cancellationToken);
        var owner=System.Windows.Application.Current.MainWindow;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var settings = LegacyPrintSettings ?? (UseWindowsPrintDialog && !report.HasPreviewPrinter ? new global::FastReport.PrintSettings() : null);
        Func<ReportLayoutDocument, Task<bool>>? print = settings is not null && report is Report product
            ? pages => settings.PrintAsync(product, pages, lifetime.Token) : null;
        string caption = LegacyPrintSettings is null ? "打印" : LegacyResources.GetText("打印", "Preview", "Print");
        using PreviewModel model = new(report, print, caption, cancellationToken);
        PreviewWindow window = new(model);
        SetOwner(window, owner);
        if (LegacyPrintSettings is not null)
        {
            window.ShowInTaskbar = global::FastReport.Utils.Config.PreviewSettings.ShowInTaskbar;
            window.Title = LegacyResources.GetText(window.Title, "Preview");
        }
        using PreviewSession session = new(cancellationToken, model.ReplaceAsync);
        using var tracking=_previews.Register(report,session,new DispatcherSynchronizationContext(_dispatcher));
        window.Closed += (_, _) => { tracking.Dispose(); session.Close(); lifetime.Cancel(); };
        window.ContentRendered += (_, _) => session.StartInitialLoad(report, layout, window.Close, () => WindowOpened?.Invoke());
        try
        {
            using var registration=cancellationToken.Register(window.RequestCancellation);
            cancellationToken.ThrowIfCancellationRequested();window.ShowDialog();
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            tracking.Dispose();
            session.Close();
            lifetime.Cancel();
            model.Close();
            await model.PendingOperation;
            await session.DrainAsync();
        }
    }
    public Task RefreshPreparedAsync(EngineReport report,ReportLayoutDocument layout,CancellationToken cancellationToken=default)
        =>_previews.RefreshAsync(report,layout,cancellationToken);
    public async Task DesignAsync(EngineReport report,CancellationToken cancellationToken=default)
    {
        _dispatcher=RequireUi(cancellationToken);var owner=System.Windows.Application.Current.MainWindow;
        using DesignerWindow window=new(report,()=>DesignSaveVersion++,cancellationToken,
            LegacyPrintSettings is null ? null : LegacyResources.GetPageNumberFormats());
        SetOwner(window, owner);
        if (LegacyPrintSettings is not null) window.Title = LegacyResources.GetText(window.Title, "Designer");
        window.Loaded+=(_,_)=>WindowOpened?.Invoke();
        using var registration=cancellationToken.Register(window.RequestCancellation);
        cancellationToken.ThrowIfCancellationRequested();window.ShowDialog();await window.Completion;
        cancellationToken.ThrowIfCancellationRequested();
        if(window.Failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(window.Failure).Throw();
    }
}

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
    private static Window? RequireUi(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!Dispatcher.UIThread.CheckAccess()||global::Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            throw new InvalidOperationException("请在Avalonia桌面应用UI线程按钮中await产品报表窗口。");
        return desktop.MainWindow;
    }
    public async Task ShowAsync(EngineReport report,CancellationToken cancellationToken=default)
    {RequireUi(cancellationToken);await ShowPreparedAsync(report,report.PreparedPages??await report.PrepareAsync(cancellationToken),cancellationToken);}
    /// <summary>在当前 Avalonia 桌面会话显示准备页，关闭时等待窗口交互和所有在途刷新结束。</summary>
    /// <param name="report">由宿主持有并提供输出策略的报表。</param>
    /// <param name="layout">本次准备的整单布局。</param>
    /// <param name="cancellationToken">取消初始绘制或关闭已打开的窗口。</param>
    /// <returns>报表可安全复用或释放时完成的任务。</returns>
    /// <exception cref="InvalidOperationException">调用线程或桌面主窗口不满足显示要求。</exception>
    public async Task ShowPreparedAsync(EngineReport report,ReportLayoutDocument layout,CancellationToken cancellationToken=default)
    {
        var owner=RequireUi(cancellationToken)??throw new InvalidOperationException("请先显示Avalonia应用主窗口。");
        PreviewWindow window = new();
        using PreviewModel model = new(report, window.SelectExportPathAsync, window.ConfirmPrintAsync, cancellationToken);
        await model.ReplaceAsync(layout, cancellationToken);
        window.DataContext = model;
        using PreviewSession session = new(cancellationToken, model.ReplaceAsync);
        using var tracking = _previews.Register(report, session, SynchronizationContext.Current ?? new UiContext());
        window.Closed += (_, _) =>
        {
            tracking.Dispose();
            session.Close();
            window.DataContext = null;
            model.Close();
        };
        try
        {
            using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(window.Close));
            cancellationToken.ThrowIfCancellationRequested();
            await window.ShowDialog(owner);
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
        var owner=RequireUi(cancellationToken)??throw new InvalidOperationException("请先显示Avalonia应用主窗口。");
        DesignerWindow window=new(report,()=>{},cancellationToken);
        try
        {
            using var registration=cancellationToken.Register(window.RequestCancellation);
            cancellationToken.ThrowIfCancellationRequested();await window.ShowDialog(owner);await window.Completion;cancellationToken.ThrowIfCancellationRequested();
            if(window.Failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(window.Failure).Throw();
        }
        finally{await window.DisposeSessionAsync();}
    }
}

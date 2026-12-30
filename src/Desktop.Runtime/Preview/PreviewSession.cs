using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Layout;

namespace ArtsReport.Desktop.Runtime.Preview;

/// <summary>统一管理窗口首屏和后续刷新。关闭时先取消工作，待退出后才允许宿主释放报表。</summary>
/// <param name="token">调用方提供的会话取消令牌。</param>
/// <param name="replace">界面线程中替换布局和选中页的入口。</param>
internal sealed class PreviewSession(CancellationToken token, Func<ReportLayoutDocument, CancellationToken, Task> replace) : IPreviewTarget, IDisposable
{
    private readonly CancellationTokenSource _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
    private readonly List<Task> _pending = [];
    private Task? _initialLoad, _latest;

    /// <summary>窗口关闭后禁止投递新布局或发送就绪通知。</summary>
    internal bool IsClosed { get; private set; }

    /// <summary>窗口打开后只启动一次首屏，已有准备结果时不再取数。</summary>
    /// <param name="report">当前预览持有的报表。</param>
    /// <param name="layout">宿主明确选择的准备页，普通预览为空。</param>
    /// <param name="close">首屏失败时请求关闭窗口，原始错误交给调用方。</param>
    /// <param name="ready">首屏发布后向宿主发送就绪消息。</param>
    internal void StartInitialLoad(Integration.Report report, ReportLayoutDocument? layout, Action close, Action? ready = null)
    {
        if (!IsClosed) _initialLoad ??= LoadAsync(report, layout, close, ready);
    }

    /// <summary>先退出窗口打开事件。若已有宿主刷新到达，等待最新一次替换，防止旧首屏再次覆盖它。</summary>
    private async Task LoadAsync(Integration.Report report, ReportLayoutDocument? layout, Action close, Action? ready)
    {
        await Task.Yield();
        var cancellation = _lifetime.Token;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (_latest is null)
            {
                layout ??= report.PreparedPages ?? await Task.Run(() => report.PrepareAsync(cancellation), cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (_latest is null) _ = ReplaceAsync(layout, cancellation);
            }
            while (_latest is { } update)
            {
                try { await update; }
                catch (Exception) when (!ReferenceEquals(update, _latest)) { continue; }
                if (ReferenceEquals(update, _latest)) break;
            }
            if (!IsClosed && !cancellation.IsCancellationRequested) ready?.Invoke();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // 手动关窗正常结束。宿主取消由窗口服务按原令牌回传。
        }
        catch
        {
            if (!IsClosed) close();
            throw;
        }
    }

    /// <inheritdoc/>
    public Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken cancellationToken)
    {
        if (IsClosed) return Task.CompletedTask;
        _pending.RemoveAll(task => task.IsCompleted);
        _latest = ReplaceCoreAsync(layout, cancellationToken);
        _pending.Add(_latest);
        return _latest;
    }
    private async Task ReplaceCoreAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, token);
        await replace(layout, linked.Token);
    }
    /// <summary>撤销尚未完成的准备、首屏渲染与后续刷新。</summary>
    internal void Close() { IsClosed = true; _lifetime.Cancel(); }

    /// <summary>等待后台工作结束，首屏失败保留原异常，后续刷新异常交给各自发起方。</summary>
    /// <returns>宿主可安全释放报表时完成的任务。</returns>
    internal async Task DrainAsync()
    {
        foreach (var task in _pending.ToArray())
            try { await task; } catch (Exception) { }
        if (_initialLoad is not null) await _initialLoad;
    }
    /// <inheritdoc/>
    public void Dispose() { Close(); _lifetime.Dispose(); }
}

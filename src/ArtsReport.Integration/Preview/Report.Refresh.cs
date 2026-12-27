using ArtsReport.Layout;

namespace ArtsReport.Integration;

public partial class Report
{
    private bool _needRefresh;
    private bool _refreshOperation;
    private long _refreshRequestVersion;

    /// <summary>宿主显式请求刷新或上次刷新未完整成功的标志；不是自动变更追踪。设置true不取数/开窗；Refresh成功才消费进入时的请求，期间新请求保留。普通Prepare不消费此标志。</summary>
    public bool NeedRefresh
    {
        get { lock (_preparationGate) { ThrowIfDisposed(); return _needRefresh; } }
        set
        {
            lock (_preparationGate)
            {
                ThrowIfDisposed(); _needRefresh = value;
                // 即使已为true，再次请求也有独立版本，避免异步刷新结束吞掉后来一次点击。
                if (value) _refreshRequestVersion++;
            }
        }
    }

    /// <summary>用当前模板/绑定重新准备并原位更新已有预览；无窗口适配器可纯后台使用。旧适配器明确拒绝，不打开新窗口或打印，不实现商业同步Refresh或交互引擎状态复用。</summary>
    /// <param name="cancellationToken">预取消不改变旧页；进入准备后的错误/取消沿原准备清缓存契约，窗口替换失败保留已成功生成的新缓存并保持NeedRefresh。</param>
    /// <returns>本次新生成的完整布局；完成表示已支持的窗口通知也完成，期间新刷新请求不会被清掉。</returns>
    public async Task<ReportLayoutDocument> RefreshAsync(CancellationToken cancellationToken = default)
    {
        IRefreshableReportWindowService? windows;
        long request;
        lock (_preparationGate)
        {
            ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested(); EnsurePreparationIdle();
            _ = Document; // FPX本身不恢复模板；必须在修改刷新状态或访问宿主前拒绝。
            windows = Windows as IRefreshableReportWindowService;
            if (Windows is not null && windows is null)
                throw new InvalidOperationException("当前窗口适配器未实现IRefreshableReportWindowService，无法原位刷新预览。");
            _needRefresh = true; request = ++_refreshRequestVersion; _refreshOperation = true;
        }
        try
        {
            ReportLayoutDocument layout = await PrepareCoreAsync(false, null, cancellationToken, refreshing: true).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (windows is not null) await windows.RefreshPreparedAsync(this, layout, cancellationToken).ConfigureAwait(false);
            lock (_preparationGate)
            {
                ThrowIfDisposed();
                // 宿主成功提交后不因迟到取消把成功伪报失败；取消由各阶段在提交前检查。
                if (_refreshRequestVersion == request) _needRefresh = false;
            }
            return layout;
        }
        catch
        {
            lock (_preparationGate) _needRefresh = true;
            throw;
        }
        finally { lock (_preparationGate) _refreshOperation = false; }
    }
}

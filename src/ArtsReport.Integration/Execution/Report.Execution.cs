namespace ArtsReport.Integration;

public partial class Report
{
    private readonly object _preparationGate = new();
    private CancellationTokenSource? _preparationCancellation;
    private bool _aborted;

    /// <summary>是否发生过Abort或当前准备被协作取消；开始下一次准备或Clear时重置，不表示普通错误。</summary>
    public bool Aborted { get { ThrowIfDisposed(); return Volatile.Read(ref _aborted); } }

    /// <summary>可从其他线程请求中止当前Prepare；合作取消数据/布局，不强杀线程、不撤销已提交的设备打印或关闭窗口。</summary>
    public void Abort()
    {
        ThrowIfDisposed();
        CancellationTokenSource? active;
        lock (_preparationGate) { Volatile.Write(ref _aborted, true); active = _preparationCancellation; }
        CancelPreparation(active);
    }

    // 将本次准备策略作为一个值传入，不让追加/限页/刷新各自复制状态入口。
    private readonly record struct PreparationRequest(bool Append, int? PageLimit, bool Refreshing);

    private CancellationTokenSource BeginPreparation(CancellationToken cancellationToken, PreparationRequest request, out int? effectiveLimit)
    {
        lock (_preparationGate)
        {
            ThrowIfDisposed(); EnsurePreparedFileIdle();
            if (_refreshOperation && !request.Refreshing) throw new InvalidOperationException("预览刷新尚未结束，请等待后再准备报表。");
            if (_preparationCancellation is not null) throw new InvalidOperationException("同一Report实例不允许并发或重入Prepare。");
            if (_standaloneEventDispatch) throw new InvalidOperationException("请等待公开生命周期事件分派结束，再准备报表。");
            EnsureRetainedScriptIdle();
            // 预算捕获和进入活动状态在同一锁内，避免属性修改插入两步之间。
            int maximum = _document?.MaxPages ?? _unloadedMaxPages;
            effectiveLimit = request.PageLimit;
            if (maximum > 0)
            {
                int remaining = maximum - (request.Append ? _prepared?.Pages.Count ?? 0 : 0);
                if (remaining <= 0) throw new InvalidOperationException("现有准备页已达到MaxPages，无法继续追加；请提高上限或重新准备。");
                effectiveLimit = request.PageLimit is int limit ? Math.Min(limit, remaining) : remaining;
            }
            CancellationTokenSource active = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _preparationCancellation = active; Volatile.Write(ref _aborted, false);
            return active;
        }
    }

    private void EndPreparation(CancellationTokenSource active)
    {
        lock (_preparationGate)
        {
            if (!ReferenceEquals(_preparationCancellation, active)) return;
            _preparationCancellation = null;
            // Dispose只请求取消，不能在Provider仍枚举绑定时清字典；由本次准备的退出端完成释放。
            // 即使成功路径刚保留脚本时发生Dispose，也不允许残留业务上下文。
            if (_disposed) ReleaseDisposedBindings();
        }
    }

    /// <summary>仅在无活动准备或该准备已退出时释放本实例持有的绑定；不枚举或Dispose宿主数据。</summary>
    private void ReleaseDisposedBindings()
    {
        try { EndScriptExecution(); }
        finally
        {
            _data.ObjectSources.Clear(); _data.InlineJsonSources.Clear(); _data.RequiredFields.Clear(); ClearGraphRegistrations();
        }
    }

    private void EnsurePreparationIdle()
    {
        lock (_preparationGate)
        {
            ThrowIfDisposed(); EnsurePreparedFileIdle();
            if (_refreshOperation) throw new InvalidOperationException("预览刷新尚未结束，请等待后再修改报表。");
            if (_preparationCancellation is not null) throw new InvalidOperationException("请先中止并等待Prepare结束，再清理Report。");
            if (_standaloneEventDispatch) throw new InvalidOperationException("请等待公开生命周期事件分派结束，再修改或清理Report。");
            EnsureRetainedScriptIdle();
        }
    }

    private void CancelCurrentPreparation()
    {
        CancellationTokenSource? active;
        lock (_preparationGate) active = _preparationCancellation;
        CancelPreparation(active);
    }

    private static void CancelPreparation(CancellationTokenSource? active)
    {
        // 不在状态锁内调用Cancel，避免外部/Provider取消回调反向等待准备线程造成死锁。
        try { active?.Cancel(); }
        catch (ObjectDisposedException) { /* 正常完成与跨线程Abort竞争时，已结束的令牌无需再取消。 */ }
    }
}

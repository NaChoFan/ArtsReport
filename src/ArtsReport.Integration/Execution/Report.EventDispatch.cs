namespace ArtsReport.Integration;

public partial class Report
{
    private bool _standaloneEventDispatch;

    private void DispatchStandaloneEvent(EventArgs e, bool start)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(e);
        using StandaloneEventScope scope = BeginStandaloneEvent();
        try
        {
            // 与准备管线共用唯一分派逻辑，但不伪造一次Prepare，不重放初始化或重新绑定业务数据。
            if (start) DispatchStartReport(e); else DispatchFinishReport(e);
            ThrowIfDisposed(); EnsureScriptWorkCompleted();
        }
        catch { _isRunning = false; throw; }
    }

    private StandaloneEventScope BeginStandaloneEvent()
    {
        lock (_preparationGate)
        {
            ThrowIfDisposed(); EnsurePreparedFileIdle();
            if (_preparationCancellation is not null || _standaloneEventDispatch)
                throw new InvalidOperationException("报表正在准备或分派生命周期事件，请等待当前调用结束。");
            EnsureRetainedScriptIdle();
            IdleScriptCall? script = _scriptSession is null && _remoteScript is null ? null : BeginIdleScriptCall();
            _standaloneEventDispatch = true;
            return new(this, script);
        }
    }

    // 同步事件不得遗留异步代码；复用短期桥，返回即失效，不把OnStart当作持久权限授予。
    private sealed class StandaloneEventScope(Report owner, IdleScriptCall? script) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose()
        {
            try { script?.Dispose(); }
            finally { lock (owner._preparationGate) owner._standaloneEventDispatch = false; }
        }
    }
}

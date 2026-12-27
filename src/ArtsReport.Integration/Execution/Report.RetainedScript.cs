using ArtsReport.Core;
using ArtsReport.Scripting;

namespace ArtsReport.Integration;

public partial class Report
{
    private bool _idleScriptInvocation;
    private int _idleScriptThread;

    private IdleScriptCall? BeginIdleScriptCall()
    {
        lock (_preparationGate)
        {
            ThrowIfDisposed(); EnsurePreparedFileIdle();
            // 准备/结束回调沿用各自现有桥；同步同线程嵌套复用本次空闲桥，不提前释放外层作用域。
            if (_preparationCancellation is not null) return null;
            if (_idleScriptInvocation)
            {
                if (_idleScriptThread != Environment.CurrentManagedThreadId)
                    throw new InvalidOperationException("同一Report实例不允许并发调用脚本方法。");
                return null;
            }
            EnsureRetainedScriptIdle();
            SyncScriptParameters();
            if (_remoteScript is null) RequireScriptSession();
            _scriptContext = new() { Parameters = CreateParameters() };
            _scriptParameters = SnapshotParameters(_scriptContext.Parameters);
            if (_scriptSession is not null) _scriptSession.Context = _scriptContext;
            _scriptHost?.Invalidate();
            _scriptHost = new(this, CancellationToken.None);
            _scriptSession?.BindHost(_scriptHost);
            _idleScriptInvocation = true; _idleScriptThread = Environment.CurrentManagedThreadId;
            return new(this, _scriptHost);
        }
    }

    private void EnsureRetainedScriptIdle()
    {
        if (_idleScriptInvocation || _scriptSession is { IsDisposed: false, HasPendingWork: true } ||
            _remoteScript?.HasPendingWork == true || _standaloneScript is not null)
            throw new InvalidOperationException("脚本方法或其返回Task尚未结束，请先等待再准备、替换模板或清理Report。");
    }

    private void RetainScriptInstance()
    {
        _isRunning = false; _scriptHost?.Invalidate(); _scriptHost = null;
        _scriptCancellation = CancellationToken.None;
        if (_scriptSession is null && _remoteScript is null) { _scriptContext = null; _scriptParameters = null; return; }
        EnsureScriptWorkCompleted(); SyncScriptParameters();
        // 不让空闲方法误读上一张单据的最后一行；新调用再绑定最新参数，但私有字段仍是同一实例。
        _scriptContext = new ReportExecutionContext { Parameters = CreateParameters() };
        _scriptParameters = SnapshotParameters(_scriptContext.Parameters);
        if (_scriptSession is not null)
        {
            _scriptSession.Context = _scriptContext;
            _scriptSession.BindHost(null);
        }
    }

    private void RetireRetainedScript()
    {
        // 只在宿主门禁已确认没有活动方法/Task后调用；异步直接写Parameters的结果可能尚未被读取。
        // 先同步真实改值（含显式null），再释放会话；未改默认值仍不冻结为运行覆盖。
        SyncScriptParameters();
        EndScriptExecution();
    }

    // 只约束标准桥的权限期；不包装/替换用户返回的Task，也不承诺强杀任意C#后台代码。
    private sealed class IdleScriptCall(Report owner, ActiveScriptHost host) : IDisposable
    {
        private object? _result;
        private bool _completed;
        internal void Complete(object? result) { _result = result; _completed = true; }
        /// <inheritdoc />
        public void Dispose()
        {
            if (_completed && _result is Task { IsCompleted: false } task) host.KeepUntilCompleted(task);
            else host.Invalidate();
            lock (owner._preparationGate)
            {
                owner._idleScriptInvocation = false; owner._idleScriptThread = 0;
                if (owner._remoteScript?.IsDisposed == true) owner.EndScriptExecution();
            }
        }
    }
}

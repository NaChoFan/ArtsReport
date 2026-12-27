namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>模板开始事件的同步脚本方法名；只修改元数据，不授予脚本执行权限。</summary>
    public string StartReportEvent { get { ThrowIfDisposed(); return Document.StartReportEvent; } set { ThrowIfDisposed(); Document.StartReportEvent = value ?? string.Empty; } }

    /// <summary>模板结束事件的同步脚本方法名，成功/失败/中止清理时由本次会话调用。</summary>
    public string FinishReportEvent { get { ThrowIfDisposed(); return Document.FinishReportEvent; } set { ThrowIfDisposed(); Document.FinishReportEvent = value ?? string.Empty; } }

    /// <summary>准备初始化成功后同步触发，可注册数据/参数；初始化失败或预取消不进入，不保证UI线程，不等待async void。</summary>
    public event EventHandler? StartReport;

    /// <summary>开始事件已进入的准备结束时同步触发一次，包括失败/取消；成功时可读准备结果，清理异常不掩盖原错误。</summary>
    public event EventHandler? FinishReport;

    /// <summary>同步设置运行状态并分派开始事件及已编译命名脚本，保留原EventArgs；不自动编译、取数或生成页面，不能与活动准备/事件并发调用。</summary>
    public void OnStartReport(EventArgs e) => DispatchStandaloneEvent(e, start: true);

    /// <summary>同步设置非运行状态并分派全部结束订阅者及已编译命名脚本；不生成页面，清理错误保留，未初始化脚本不会因本调用获得执行授权。</summary>
    public void OnFinishReport(EventArgs e) => DispatchStandaloneEvent(e, start: false);

    private void RaiseStartReport() => DispatchStartReport(EventArgs.Empty);
    private void RaiseFinishReport() => DispatchFinishReport(EventArgs.Empty);

    private void DispatchStartReport(EventArgs e)
    {
        _isRunning = true;
        StartReport?.Invoke(this, e);
        // 同步宿主事件不能遗留Task再让命名脚本进入同一实例；先拒绝，不能等脚本已经执行后再报错。
        EnsureScriptWorkCompleted();
        InvokeNamedScriptEvent(_document?.StartReportEvent, e);
    }

    private void DispatchFinishReport(EventArgs e)
    {
        _isRunning = false;
        // 一个订阅者清理失败不应阻止其余订阅者释放业务资源；仍将全部异常交还宿主。
        Delegate[] handlers = FinishReport?.GetInvocationList() ?? [];
        List<Exception>? errors = null;
        foreach (Delegate handler in handlers)
        {
            try { ((EventHandler)handler)(this, e); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }
        if (_scriptFinishError is not null) (errors ??= []).Add(_scriptFinishError);
        else
        {
            try
            {
                EnsureScriptWorkCompleted();
                InvokeNamedScriptEvent(_document?.FinishReportEvent, e);
                if (_scriptSession?.HasPendingWork == true) throw new ArtsReport.Scripting.ReportScriptException("结束处理函数留下未等待的脚本Task，不能发布成功结果。");
            }
            catch (Exception error) { (errors ??= []).Add(error); }
        }
        if (errors is { Count: 1 }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors is { Count: > 1 }) throw new AggregateException("报表结束事件的多个订阅者执行失败。", errors);
    }
}

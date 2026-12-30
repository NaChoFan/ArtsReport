using System.Runtime.CompilerServices;
using ArtsReport.Core;
using ArtsReport.Integration.ScriptHosting;
using ArtsReport.Scripting;

namespace ArtsReport.Integration;

public partial class Report
{
    private bool _allowScriptExecution;
    private bool _isRunning;
    private CSharpReportScriptSession? _scriptSession;
    private ReportExecutionContext? _scriptContext;
    private Dictionary<string, object?>? _scriptParameters;
    private CancellationToken _scriptCancellation;
    private ActiveScriptHost? _scriptHost;
    private TimeSpan _scriptWaitTimeout = TimeSpan.FromSeconds(RuntimeFeature.IsDynamicCodeSupported ? 5 : 30);
    private Exception? _scriptFinishError;

    /// <summary>宿主审核当前模板后显式允许Prepare执行其顶层C#初始化与表达式；默认false，换模板/Clear撤销，不存入模板。</summary>
    /// <remarks>原生应用在准备时按需启动随包部署的 ScriptHost。授权仅适用于可信模板。</remarks>
    public bool AllowScriptExecution
    {
        get { ThrowIfDisposed(); return _allowScriptExecution; }
        set
        {
            ThrowIfDisposed(); EnsurePreparationIdle();
            if (value && !CSharpReportScriptEngine.IsIncluded)
                throw new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable);
            if (!value) RetireRetainedScript();
            _allowScriptExecution = value;
        }
    }

    /// <summary>是否进入报表运行阶段；StartReport时为true，FinishReport前转false，编译初始化阶段不视为运行。</summary>
    public bool IsRunning { get { ThrowIfDisposed(); return _isRunning; } }

    /// <summary>脚本等待超时，须大于0。进程内默认5秒，不保证中断同步代码。独立宿主默认30秒，包含每次请求的启动和编译时间，超时后终止本次会话。</summary>
    public TimeSpan ScriptWaitTimeout
    {
        get { ThrowIfDisposed(); return _scriptWaitTimeout; }
        set
        {
            ThrowIfDisposed(); EnsurePreparationIdle();
            if (value <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(value), "脚本等待超时须大于0。");
            _scriptWaitTimeout = value;
        }
    }

    /// <summary>在当前脚本实例计算一个C#表达式；不运行时返回null，未授权或编译错误明确失败，不回退代码原文。</summary>
    public object? Calc(string expression)
    {
        ThrowIfDisposed();
        if (!_isRunning || string.IsNullOrWhiteSpace(expression)) return null;
        using IdleScriptCall? idle = BeginIdleScriptCall();
        object? result = RuntimeFeature.IsDynamicCodeSupported
            ? RequireScriptSession().Evaluate(expression, _scriptCancellation)
            : RequireRemoteScript().Send(ScriptOperation.Evaluate, expression, _scriptContext!);
        SyncScriptParameters(); idle?.Complete(result); return result;
    }

    /// <summary>在当前脚本中异步计算表达式，可用await；调用者必须在运行上下文有效期间等待，禁止async void事件。</summary>
    public Task<object?> CalcAsync(string expression, CancellationToken cancellationToken = default) =>
        RuntimeFeature.IsDynamicCodeSupported
            ? CalcLocalAsync(expression, cancellationToken)
            : CalcRemoteAsync(expression, cancellationToken);

    /// <summary>独立进程只收发表达式和结果，不在原生应用的异步状态机里生成 Roslyn 调用。</summary>
    private async Task<object?> CalcRemoteAsync(string expression, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        if (!_isRunning || string.IsNullOrWhiteSpace(expression)) return null;
        using IdleScriptCall? idle = BeginIdleScriptCall();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(_scriptCancellation, cancellationToken);
        RemoteScriptSession remote = RequireRemoteScript();
        object? value = await remote.SendAsync(ScriptOperation.EvaluateAsync, expression, _scriptContext!, linked.Token).ConfigureAwait(false);
        if (!_isRunning || !ReferenceEquals(remote, _remoteScript)) throw new InvalidOperationException("报表脚本运行上下文已结束。");
        SyncScriptParameters(); idle?.Complete(value); return value;
    }

    /// <summary>进程内异步求值保留原有会话验证与失败清理语义。</summary>
    private async Task<object?> CalcLocalAsync(string expression, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        if (!_isRunning || string.IsNullOrWhiteSpace(expression)) return null;
        CSharpReportScriptSession session = RequireScriptSession();
        using IdleScriptCall? idle = BeginIdleScriptCall();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(_scriptCancellation, cancellationToken);
        try
        {
            object? result = await session.EvaluateAsync(expression, linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            if (!_isRunning || !ReferenceEquals(session, _scriptSession)) throw new InvalidOperationException("报表脚本运行上下文已结束。");
            SyncScriptParameters(); idle?.Complete(result); return result;
        }
        catch
        {
            // 手动运行没有Prepare的finally接管；取消/超时已毒化会话，须退役以允许宿主OnFinish清理。
            // 活动Prepare仍由原清理管线处理，保留命名结束不可运行的诊断，不能在这里吞掉它。
            if (_preparationCancellation is null && ReferenceEquals(session, _scriptSession) && session.IsDisposed) EndScriptExecution();
            throw;
        }
    }

    private CSharpReportScriptSession RequireScriptSession() => _scriptSession
        ?? throw new ReportScriptException("当前模板未获宿主AllowScriptExecution授权，不能执行Calc或C#模板代码。");

    /// <summary>只允许从已授权并初始化的模板会话求值。</summary>
    private RemoteScriptSession RequireRemoteScript() => _remoteScript
        ?? throw new ReportScriptException("当前模板未获宿主AllowScriptExecution授权，不能执行Calc或C#模板代码。");

    /// <summary>按完整参数路径读取变量值，与GetParameterValue共享同一入口；缺失返回null。</summary>
    public object? GetVariableValue(string name) => GetParameterValue(name);

    /// <summary>准备后可继续调用脚本方法。进程内保留原值和 Task，独立宿主支持同步方法及可传输值。换模板、撤销授权或准备失败后无实例则返回 null。</summary>
    public object? InvokeMethod(string name, object?[]? arguments)
    {
        ThrowIfDisposed();
        if (_scriptSession is null && _remoteScript is null) return null;
        using IdleScriptCall? idle = BeginIdleScriptCall();
        object? result = RuntimeFeature.IsDynamicCodeSupported
            ? RequireScriptSession().InvokeMethod(name, arguments, _scriptCancellation)
            : RequireRemoteScript().Send(ScriptOperation.Invoke, name, _scriptContext!, arguments);
        SyncScriptParameters(); idle?.Complete(result); return result;
    }

    private async Task InitializeScriptAsync(CancellationToken cancellationToken)
    {
        _scriptFinishError = null;
        string start = Document.StartReportEvent, finish = Document.FinishReportEvent;
        if ((!string.IsNullOrWhiteSpace(start) || !string.IsNullOrWhiteSpace(finish)) && !_allowScriptExecution)
            throw new ReportScriptException("模板声明了命名脚本事件，须由宿主审核后显式允许脚本执行。");
        if (_allowScriptExecution)
        {
            // 原生编译器可移除整个 Roslyn 初始化分支，未授权时也不会创建子进程。
            if (RuntimeFeature.IsDynamicCodeSupported)
                await CreateScriptSessionAsync(start, finish, cancellationToken).ConfigureAwait(false);
            else await InitializeRemoteScriptAsync(cancellationToken).ConfigureAwait(false);
        }
        _isRunning = true;
    }

    /// <summary>仅在宿主已授权且运行时支持动态代码时装载引用、初始化脚本并验证事件签名。</summary>
    /// <param name="start">可选的开始事件方法名。</param>
    /// <param name="finish">可选的结束事件方法名。</param>
    /// <param name="cancellationToken">当前准备批次的取消令牌。</param>
    /// <returns>事件和脚本参数都已就绪时完成的任务。</returns>
    private async Task CreateScriptSessionAsync(string start, string finish, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(start)) CSharpReportScriptSession.ValidateMethodName(start);
        if (!string.IsNullOrWhiteSpace(finish)) CSharpReportScriptSession.ValidateMethodName(finish);
        _scriptContext = new() { Parameters = CreateParameters() };
        _scriptParameters = SnapshotParameters(_scriptContext.Parameters); _scriptCancellation = cancellationToken;
        _scriptHost = new(this, cancellationToken);
        ScriptExecutionOptions options = new() { AllowScriptExecution = true, ExecutionContext = _scriptContext, ReportHost = _scriptHost, Timeout = _scriptWaitTimeout };
        if (!string.IsNullOrWhiteSpace(start)) options.RequiredEventHandlers.Add(start);
        if (!string.IsNullOrWhiteSpace(finish)) options.RequiredEventHandlers.Add(finish);
        options.References.AddRange(ResolveScriptReferences(cancellationToken));
        _scriptSession = await new CSharpReportScriptEngine().CreateSessionAsync(Document.ScriptCode, options, cancellationToken).ConfigureAwait(false);
        if (_scriptSession.HasPendingWork) throw new ReportScriptException("模板初始化返回了尚未等待的Task，不能开始报表运行。");
        if (!string.IsNullOrWhiteSpace(start)) _scriptSession.ValidateEventHandler(start);
        if (!string.IsNullOrWhiteSpace(finish)) _scriptSession.ValidateEventHandler(finish);
        SyncScriptParameters();
    }

    private void BeginScriptFinishScope()
    {
        _isRunning = false; _scriptHost?.Invalidate(); _scriptHost = null;
        _scriptCancellation = CancellationToken.None;
        if (_remoteScript is { IsDisposed: true } or { HasPendingWork: true })
        {
            if (!_remoteScript.IsDisposed || !string.IsNullOrWhiteSpace(Document.FinishReportEvent))
                _scriptFinishError = new ReportScriptException("ScriptHost 已中断或尚有未完成任务，不能继续执行命名结束事件。");
            _remoteScript.Dispose(); _remoteScript = null;
        }
        if (_scriptSession is null) return;
        if (_scriptSession.IsDisposed || _scriptSession.HasPendingWork)
        {
            if (!_scriptSession.IsDisposed || !string.IsNullOrWhiteSpace(Document.FinishReportEvent))
                _scriptFinishError = new ReportScriptException("脚本有未完成或已取消的执行，不能并发进入命名结束清理；宿主结束订阅者仍会执行。");
            _scriptSession.Dispose(); _scriptSession = null; _scriptContext = null; _scriptParameters = null;
            return;
        }
        // 结束清理使用新的标准桥，不继承已取消的准备令牌；原运行桥保持永久失效，不重新激活旧引用。
        _scriptHost = new(this, CancellationToken.None);
        _scriptSession.BindHost(_scriptHost);
    }

    private void InvokeNamedScriptEvent(string? name, EventArgs e)
    {
        // 公开On入口不隐式编译；只有Prepare已明确授权并初始化的实例才可调用脚本。
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            _remoteScript?.Send(ScriptOperation.Event, name, _scriptContext!);
            SyncScriptParameters();
            return;
        }
        if (_scriptSession is null) return;
        CSharpReportScriptSession session = RequireScriptSession();
        session.ValidateEventHandler(name);
        session.InvokeMethod(name, [this, e], _scriptCancellation);
        SyncScriptParameters();
    }

    private void BindScriptContext(ReportExecutionContext context)
    {
        _scriptContext = context;
        if (_scriptSession is null && _remoteScript is null) return;
        if (_scriptSession is not null) _scriptSession.Context = context;
        _scriptParameters = SnapshotParameters(context.Parameters);
    }

    private void EnsureScriptWorkCompleted()
    {
        if (_scriptSession?.HasPendingWork == true || _remoteScript?.HasPendingWork == true)
            throw new ReportScriptException("脚本仍有未完成的求值或方法Task，须等待后再继续准备/发布，不能从同步事件遗留异步工作。");
    }

    private object? EvaluateScriptExpression(string expression, ReportExecutionContext context)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return RequireRemoteScript().Send(ScriptOperation.Evaluate, expression, context, inLayout: true);
        CSharpReportScriptSession session = RequireScriptSession();
        ReportExecutionContext previous = session.Context;
        session.Context = context; _scriptContext = context;
        try { object? result = session.Evaluate(expression, _scriptCancellation); SyncScriptParameters(); return result; }
        finally { session.Context = previous; _scriptContext = previous; }
    }

    private void SyncScriptParameters()
    {
        if (_scriptContext is null || _scriptParameters is null) return;
        // 仅回写实际改变的参数；不能把未改默认值固化成覆盖，阻止下一次模板默认值调整生效。
        foreach (string name in _scriptContext.Parameters.Names)
            if (!_scriptParameters.TryGetValue(name, out object? before) || !Equals(before, _scriptContext.Parameters.Get(name)))
                _data.Parameters.Set(name, _scriptContext.Parameters.Get(name));
        _scriptParameters = SnapshotParameters(_scriptContext.Parameters);
    }

    private static Dictionary<string, object?> SnapshotParameters(ReportParameterBag parameters)
        => parameters.Names.ToDictionary(name => name, parameters.Get, StringComparer.OrdinalIgnoreCase);

    private void EndScriptExecution()
    {
        _isRunning = false; _scriptHost?.Invalidate(); _scriptHost = null;
        _scriptSession?.Dispose(); _scriptSession = null;
        _remoteScript?.Dispose(); _remoteScript = null;
        _scriptContext = null; _scriptParameters = null; _scriptCancellation = default; _scriptFinishError = null;
    }
}

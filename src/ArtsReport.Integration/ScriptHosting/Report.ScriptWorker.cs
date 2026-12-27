using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Integration.ScriptHosting;
using ArtsReport.Scripting;
using ArtsReport.Scripting.Scripts;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>仅由独立宿主调用。每帧沿用和常规准备相同的参数、事件验证及脚本桥，编译后的实例留在本进程。</summary>
    internal async Task<ScriptReply> DispatchScriptRequestAsync(ScriptRequest request, ScriptTemplate template)
    {
        try
        {
            if (request.Version != ScriptProtocolJsonContext.Version)
                throw new ReportScriptException("ScriptHost 协议版本不匹配，请完整更新发布目录。");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(request.Culture);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(request.UICulture);
            if (request.Template is { } bytes) _document = template.Read(bytes);
            _scriptWaitTimeout = request.Timeout;
            _needRefresh = request.NeedRefresh;
            _isRunning = request.Running;
            using var active = BeginPreparation(default, new(false, null, false), out _);
            try
            {
                _aborted = request.Aborted;
                object? result = await RunWorkerOperationAsync(request, active.Token).ConfigureAwait(false);
                EnsureScriptWorkCompleted();
                var parameters = ScriptValue.FromParameters(request.Operation == ScriptOperation.Execute
                    ? CreateParameters() : _scriptContext!.Parameters);
                foreach (var (key, original) in request.Context.Parameters)
                    if (parameters.TryGetValue(key, out var value) && value.SameValue(original)) parameters.Remove(key);
                return new ScriptReply
                {
                    Version = ScriptProtocolJsonContext.Version,
                    Result = ScriptValue.From(result),
                    Parameters = parameters.Count > 0 ? parameters : null,
                    Template = request.InLayout ? null : template.Capture(Document),
                    NeedRefresh = NeedRefresh, Aborted = Aborted
                };
            }
            catch (OperationCanceledException) when (active.IsCancellationRequested)
            {
                // 脚本在命名事件或表达式中调用 Report.Abort，交给主程序原有的取消与结束清理管线。
                return new ScriptReply { Version = ScriptProtocolJsonContext.Version, Aborted = true, NeedRefresh = NeedRefresh };
            }
            finally { EndPreparation(active); }
        }
        catch (Exception error)
        {
            return new ScriptReply
            {
                Version = ScriptProtocolJsonContext.Version,
                ExpressionError = error is ReportExpressionException,
                Error = error is ReportExpressionException or ReportScriptException or ArgumentException
                    ? error.Message : "ScriptHost 执行脚本失败。"
            };
        }
    }

    /// <summary>只有授权后发出的首个请求可装载额外程序集。后续求值仅切换当前行及脚本桥。</summary>
    private async Task<object?> RunWorkerOperationAsync(ScriptRequest request, CancellationToken cancellationToken)
    {
        ReportExecutionContext context = request.Context.Restore(_scriptContext, Document);
        if (request.Operation is ScriptOperation.Initialize or ScriptOperation.Execute)
        {
            if (_scriptSession is not null) throw new ReportScriptException("ScriptHost 会话已初始化。");
            foreach (var name in context.Parameters.Names) SetParameter(name, context.Parameters.Get(name));
            foreach (string reference in request.References)
            {
                try { RegisterAssembly(ScriptAssemblyResolver.Resolve(reference)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException)
                { throw new ReportScriptException("无法装载已注册的程序集，请随应用部署对应的托管 DLL。", ex); }
            }
            if (request.Operation == ScriptOperation.Execute)
                return await ExecuteLocalScriptAsync(request.Code, cancellationToken, request.Timeout).ConfigureAwait(false);

            _allowScriptExecution = true;
            await InitializeScriptAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        CSharpReportScriptSession session = RequireScriptSession();
        BindScriptContext(context);
        if (request.Operation == ScriptOperation.Retain)
        {
            _scriptHost?.Invalidate();
            _scriptHost = null;
            session.BindHost(null);
            _scriptCancellation = default;
            return null;
        }
        _scriptCancellation = cancellationToken;
        // 初始化时保存的 Report 桥可继续用于后续行。结束和空闲调用使用独立的桥。
        if (!_isRunning || _scriptHost is null)
        {
            _scriptHost?.Invalidate();
            _scriptHost = new(this, cancellationToken);
            session.BindHost(_scriptHost);
        }
        switch (request.Operation)
        {
            case ScriptOperation.Evaluate: return session.Evaluate(request.Code, cancellationToken);
            case ScriptOperation.EvaluateAsync: return await session.EvaluateAsync(request.Code, cancellationToken).ConfigureAwait(false);
            case ScriptOperation.Invoke: return session.InvokeMethod(request.Code, request.Arguments?.Select(value => value.ToObject()).ToArray(), cancellationToken);
            case ScriptOperation.Event:
                InvokeNamedScriptEvent(request.Code, EventArgs.Empty);
                return null;
            case ScriptOperation.EndLayout: return null;
            default: throw new ReportScriptException("ScriptHost 收到未知操作。");
        }
    }
}

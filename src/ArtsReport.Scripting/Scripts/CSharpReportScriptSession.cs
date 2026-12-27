using System.Runtime.ExceptionServices;
using System.Reflection;
using ArtsReport.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Scripting;

namespace ArtsReport.Scripting;

/// <summary>保存一次可信C#运行的变量/方法；串行使用，不是安全沙箱或可强杀容器。</summary>
public sealed class CSharpReportScriptSession : IDisposable
{
    private ScriptState<object?>? _state;
    private readonly ScriptOptions _settings;
    private readonly ReportScriptGlobals _globals;
    private readonly TimeSpan _timeout;
    private readonly Dictionary<string, Script<object?>> _expressions = new(StringComparer.Ordinal);
    private int _busy;
    private int _synchronousThread;
    private int _synchronousDepth;
    private bool _disposed;
    private object? _invocationTarget;
    private readonly List<Task> _pendingMethods = [];

    /// <summary>是否已释放，供宿主在失败清理时判断；释放后不再调用旧脚本。</summary>
    public bool IsDisposed => _disposed;

    /// <summary>是否有未结束求值或已返回但未结束的Task方法；不代表能追踪任意用户后台线程。</summary>
    public bool HasPendingWork
    {
        get { ThrowIfDisposed(); return Volatile.Read(ref _busy) != 0 || _pendingMethods.Any(task => !task.IsCompleted); }
    }

    /// <summary>在没有活动求值/Task时更新标准宿主桥；原桥由调用方失效，不把切换视为沙箱。</summary>
    public void BindHost(IReportScriptHost? host)
    {
        ThrowIfDisposed();
        if (HasPendingWork) throw new InvalidOperationException("脚本仍有未完成任务，不能切换宿主上下文。");
        _globals.SetHost(host);
    }

    /// <summary>预检命名事件签名，拒绝async void/Task事件，尚不执行其方法体。</summary>
    public void ValidateEventHandler(string name)
    { ThrowIfDisposed(); ValidateMethodName(name); CSharpScriptMethodInvoker.ValidateEventHandler(_invocationTarget!, name); }

    /// <summary>验证一个元数据方法标识符，不接受成员路径或调用代码。</summary>
    public static void ValidateMethodName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!SyntaxFacts.IsIdentifierStartCharacter(name[0]) || name.Skip(1).Any(character => !SyntaxFacts.IsIdentifierPartCharacter(character)))
            throw new ArgumentException("脚本方法名称必须是单个有效标识符，不能包含调用代码或成员路径。", nameof(name));
    }

    internal CSharpReportScriptSession(ScriptState<object?> state, ScriptOptions settings, ReportScriptGlobals globals, TimeSpan timeout, object invocationTarget)
    { _state = state; _settings = settings; _globals = globals; _timeout = timeout; _invocationTarget = invocationTarget; InitialReturnValue = state.ReturnValue; TrackTask(state.ReturnValue); }

    /// <summary>初始化代码返回值；后续求值不覆盖此值。</summary>
    public object? InitialReturnValue { get; }

    /// <summary>当前数据/参数上下文，可在布局进入一行时重绑定，变量仍属于同一脚本实例。</summary>
    public ReportExecutionContext Context
    {
        get { ThrowIfDisposed(); return _globals.Context; }
        set
        {
            ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(value);
            if (!ReferenceEquals(_globals.Context, value) && HasPendingWork) throw new InvalidOperationException("脚本求值或方法Task尚未结束，不能切换运行数据行上下文。");
            _globals.Context = value;
        }
    }

    /// <summary>同步求值，支持会话变量/方法；拒绝顶层await，不阻塞等待异步任务。</summary>
    public object? Evaluate(string expression, CancellationToken cancellationToken = default)
    {
        Enter(true);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string code = CSharpReportExpression.Prepare(expression, _globals);
            ExpressionSyntax syntax = CSharpReportExpression.Parse(code);
            if (HasTopLevelAwait(syntax))
                throw new ReportExpressionException("同步Calc不等待await表达式，请使用CalcAsync并等待完成。");
            Task<ScriptState<object?>> evaluation = GetExpression(code).RunFromAsync(_state!, cancellationToken: cancellationToken);
            // 没有顶层await的提交同步完成；只取已完成结果，不以.Result/Wait阻塞UI同步上下文。
            if (!evaluation.IsCompleted) throw new ReportScriptException("同步表达式产生异步提交，请改用异步求值。");
            ScriptState<object?> next = evaluation.GetAwaiter().GetResult();
            ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
            TrackTask(next.ReturnValue); return next.ReturnValue;
        }
        catch (Exception error) { ExceptionDispatchInfo.Capture(NormalizeError(error)).Throw(); throw; }
        finally { Exit(true); }
    }

    /// <summary>异步求值，可用await；必须等待完成，不允许异步求值期间并发/重入。</summary>
    public async Task<object?> EvaluateAsync(string expression, CancellationToken cancellationToken = default)
    {
        Enter(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string code = CSharpReportExpression.Prepare(expression, _globals);
            bool asynchronous = HasTopLevelAwait(CSharpReportExpression.Parse(code));
            ScriptState<object?> next = await GetExpression(code, asynchronous).RunFromAsync(_state!, cancellationToken: cancellationToken)
                .WaitAsync(_timeout, cancellationToken).ConfigureAwait(false);
            object? result = asynchronous
                ? await ((Task<object?>)next.ReturnValue!).WaitAsync(_timeout, cancellationToken).ConfigureAwait(false)
                : next.ReturnValue;
            ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
            TrackTask(result);
            return result;
        }
        catch (Exception error)
        {
            // 取消/超时后用户异步代码可能尚未退出，不能再次使用共享变量，让两个提交交错执行。
            if (error is OperationCanceledException or TimeoutException) Dispose();
            ExceptionDispatchInfo.Capture(NormalizeError(error)).Throw(); throw;
        }
        finally { Exit(false); }
    }

    private void Enter(bool synchronous)
    {
        ThrowIfDisposed();
        if (Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
        {
            if (synchronous) { _synchronousThread = Environment.CurrentManagedThreadId; _synchronousDepth = 1; }
            return;
        }
        // 同线程同步脚本可再调用Report.Calc；异步等待期间和其他线程仍拒绝，避免提交交错。
        if (synchronous && _synchronousThread == Environment.CurrentManagedThreadId && _synchronousDepth is > 0 and < 64)
        { _synchronousDepth++; return; }
        throw new InvalidOperationException("脚本会话正在异步/其他线程求值，或同步Calc嵌套已达64层限制。");
    }

    /// <summary>用原始CLR参数调用当前脚本的方法，支持私有方法/运行时重载；null参数数组表示无参数，方法返回Task时不隐式等待。</summary>
    public object? InvokeMethod(string name, object?[]? arguments, CancellationToken cancellationToken = default)
    {
        Enter(true);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateMethodName(name);
            try
            {
                // 对真实脚本实例只执行一次CLR调用；void/有返回值混合重载不通过失败重试判断返回类型。
                object? result = CSharpScriptMethodInvoker.Invoke(_invocationTarget!, name, arguments);
                ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
                TrackTask(result);
                return result;
            }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(NormalizeError(error.InnerException)).Throw(); throw; }
            catch (Exception error) { ExceptionDispatchInfo.Capture(NormalizeError(error)).Throw(); throw; }
        }
        finally { Exit(true); }
    }

    private void TrackTask(object? value)
    {
        _pendingMethods.RemoveAll(task => task.IsCompleted);
        if (value is Task { IsCompleted: false } task) _pendingMethods.Add(task);
    }

    private void Exit(bool synchronous)
    {
        if (synchronous && --_synchronousDepth > 0) return;
        _synchronousThread = 0; Volatile.Write(ref _busy, 0);
    }

    private static bool HasTopLevelAwait(ExpressionSyntax syntax) => syntax.DescendantNodesAndSelf().OfType<AwaitExpressionSyntax>()
        .Any(node => !node.Ancestors().OfType<AnonymousFunctionExpressionSyntax>().Any(lambda => syntax.Span.Contains(lambda.Span)));

    private Script<object?> GetExpression(string code, bool asynchronous = false)
    {
        string key = asynchronous ? "async\0" + code : code;
        if (_expressions.TryGetValue(key, out Script<object?>? cached)) return cached;
        // Calc不接受额外声明语句；表达式内out var等局部属于本次提交，初始化变量共享而不累积逐行链。
        Script<object?> expression = asynchronous ? CreateAsyncExpression(code) : _state!.Script.ContinueWith<object?>(code, _settings);
        if (_expressions.Count < 256) _expressions.Add(key, expression);
        return expression;
    }

    private Script<object?> CreateAsyncExpression(string code)
    {
        // await位于真正async Lambda中，而不是脚本顶层的上下文关键字歧义区；Lambda仍捕获同一初始化实例。
        const string prefix = "((System.Func<System.Threading.Tasks.Task<object>>)(async () => ";
        Script<object?> candidate = _state!.Script.ContinueWith<object?>(prefix + "(object)(" + code + ")))()", _settings);
        Compilation compilation = candidate.GetCompilation();
        SyntaxTree tree = compilation.SyntaxTrees.Last();
        var lambda = tree.GetRoot().DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().First();
        if (lambda.ExpressionBody is CastExpressionSyntax { Expression: ParenthesizedExpressionSyntax operand } &&
            compilation.GetSemanticModel(tree).GetTypeInfo(operand.Expression).Type?.SpecialType == SpecialType.System_Void)
        {
            // await Task的结果为void，实际等待后返回null；不能强转void为object，也不能跳过等待。
            return _state.Script.ContinueWith<object?>(prefix + "{ " + code + "; return null; }))()", _settings);
        }
        return candidate;
    }

    internal static Exception NormalizeError(Exception error) => error switch
    {
        OperationCanceledException or ObjectDisposedException or ReportExpressionException or ReportScriptException => error,
        CompilationErrorException compile => new ReportScriptException("C#脚本编译失败。" + Environment.NewLine + string.Join(Environment.NewLine, compile.Diagnostics), compile),
        TimeoutException => new ReportScriptException("C#脚本等待超时；此限制不保证终止用户代码。", error),
        _ => new ReportScriptException("C#脚本执行失败。", error),
    };

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>释放本会话状态引用，不强杀代码或保证卸载动态程序集。</summary>
    public void Dispose() { _disposed = true; _state = null; _invocationTarget = null; _expressions.Clear(); _pendingMethods.Clear(); }
}

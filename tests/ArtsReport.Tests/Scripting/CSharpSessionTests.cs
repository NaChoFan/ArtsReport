using ArtsReport.Core;
using ArtsReport.Scripting;
using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Scripting;

/// <summary>活动C#会话的真实编译/状态回归，只执行测试纯函数或受控Task，不访问外部系统。</summary>
[Collection(nameof(ScriptTimingCollection))]
public sealed class CSharpSessionTests
{
    /// <summary>原始Roslyn与会话计算均支持真正的await，不以Task包装同步结果代替。</summary>
    [Fact]
    public async Task AwaitWorksInOriginalAndSessionPipelines()
    {
        Assert.Equal(42, await new CSharpReportScriptEngine().ExecuteAsync("await System.Threading.Tasks.Task.FromResult(42)", new() { AllowScriptExecution = true }));
        using var session = await CreateAsync("");
        Assert.Equal(42, await session.EvaluateAsync("await System.Threading.Tasks.Task.FromResult(42)"));
    }
    /// <summary>无结果Task实际等待后返回null，嵌套await保留表达式的副作用顺序。</summary>
    [Fact]
    public async Task AwaitVoidAndNestedAwaitPreserveEvaluationOrder()
    {
        using var session = await CreateAsync("int count = 0;");
        Assert.Null(await session.EvaluateAsync("await System.Threading.Tasks.Task.Delay(5)"));
        Assert.Equal(3, await session.EvaluateAsync("(++count) + await System.Threading.Tasks.Task.FromResult(2)"));
        Assert.Equal(1, session.Evaluate("count"));
    }

    /// <summary>等待超时废弃会话，受控任务最终释放，不遗留无界执行。</summary>
    [Fact]
    public async Task AsyncTimeoutInvalidatesSession()
    {
        TaskCompletionSource<int> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ReportExecutionContext context = new(); context.Parameters.Set("Task", gate.Task);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context, Timeout = TimeSpan.FromMilliseconds(50) });
        try
        {
            var error = await Assert.ThrowsAsync<ReportScriptException>(() => session.EvaluateAsync("await (System.Threading.Tasks.Task<int>)Parameters.Get(\"Task\")"));
            Assert.IsType<TimeoutException>(error.InnerException);
            Assert.Throws<ObjectDisposedException>(() => session.Evaluate("1 + 2"));
        }
        finally { gate.TrySetResult(1); }
    }

    /// <summary>同表达式缓存不重新初始化变量，方法副作用可被下一次求值观察。</summary>
    [Fact]
    public async Task VariablesAndMethodsShareOneInitialization()
    {
        using var session = await CreateAsync("int count = 0; decimal rate = 12.3456m; decimal Total(decimal q) { count++; return q * rate; }");
        Assert.Equal(37.0368m, Assert.IsType<decimal>(session.Evaluate("Total(3m)")));
        Assert.Equal(37.0368m, Assert.IsType<decimal>(session.Evaluate("Total(3m)")));
        Assert.Equal(2, session.Evaluate("count"));
        Assert.Equal(4, session.Evaluate("count = 4")); Assert.Equal(4, session.Evaluate("count"));
    }

    /// <summary>私有字段/方法不退化为仅常量求值。</summary>
    [Fact]
    public async Task PrivateScriptMembersRemainAccessible()
    {
        using var session = await CreateAsync("private int counter = 0; private int Next() { return ++counter; }");
        Assert.Equal(1, session.Evaluate("Next()")); Assert.Equal(1, session.Evaluate("counter"));
    }

    /// <summary>字段与参数读真实CLR值，重新绑定行后缓存表达式不能读到旧行。</summary>
    [Fact]
    public async Task ExpressionCacheUsesCurrentContext()
    {
        using var session = await CreateAsync("");
        session.Context = new() { CurrentRow = new(new Dictionary<string, object?> { ["Price"] = 12.3456m }) };
        session.Context.Parameters.Set("Qty", 3m);
        Assert.Equal(37.0368m, Assert.IsType<decimal>(session.Evaluate("[Fields.Price] * [Parameters.Qty]")));
        session.Context = new() { CurrentRow = new(new Dictionary<string, object?> { ["Price"] = 10m }) };
        session.Context.Parameters.Set("Qty", 2m);
        Assert.Equal(20m, Assert.IsType<decimal>(session.Evaluate("[Fields.Price] * [Parameters.Qty]")));
    }

    /// <summary>字符串/注释/插值静态部分受保护，数组下标不能误当报表字段。</summary>
    [Fact]
    public async Task LiteralsCommentsAndArrayIndexesAreNotRewritten()
    {
        using var session = await CreateAsync("int[] values = new[] { 7, 9 };");
        Assert.Equal(9, session.Evaluate("values[1]"));
        Assert.Equal("[Fields.Price]", session.Evaluate("\"[Fields.Price]\""));
        session.Context.Parameters.Set("Qty", 3m);
        Assert.Equal("[Fields.Price] = 3", session.Evaluate("$\"[Fields.Price] = {Parameters.Qty}\""));
        Assert.Equal(3, session.Evaluate("1 /* [Fields.Price] */ + 2"));
    }

    /// <summary>单个表达式限制、未知名称与运行错误都明确失败，不能返回代码原文。</summary>
    [Fact]
    public async Task InvalidExpressionsDoNotFallBackToText()
    {
        using var session = await CreateAsync("");
        Assert.Throws<ReportExpressionException>(() => session.Evaluate("1; 2"));
        Assert.Throws<ReportScriptException>(() => session.Evaluate("MissingVariable"));
        Assert.Throws<ReportScriptException>(() => session.Evaluate("1 / int.Parse(\"0\")"));
        Assert.Equal(3, session.Evaluate("1 + 2"));
    }

    /// <summary>异步表达式可等待Task；运行期间第二次求值拒绝，结束后可继续使用。</summary>
    [Fact]
    public async Task AsyncAwaitAndConcurrentGuardAreReal()
    {
        TaskCompletionSource<int> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ReportExecutionContext context = new(); context.Parameters.Set("Task", gate.Task);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Task<object?> calculation = session.EvaluateAsync("await (System.Threading.Tasks.Task<int>)Parameters.Get(\"Task\")");
        try
        {
            Assert.False(calculation.IsCompleted);
            Assert.Throws<InvalidOperationException>(() => session.Evaluate("1 + 2"));
            Assert.Throws<InvalidOperationException>(() => session.Context = new());
        }
        finally { gate.TrySetResult(42); }
        Assert.Equal(42, await calculation.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(3, session.Evaluate("1 + 2"));
        Assert.Throws<ReportExpressionException>(() => session.Evaluate("await System.Threading.Tasks.Task.FromResult(1)"));
    }

    /// <summary>取消异步等待后会话不可复用，避免尚未结束的用户代码与新提交争用状态。</summary>
    [Fact]
    public async Task CancellationPoisonsAsyncSessionAndRetainsCancellation()
    {
        TaskCompletionSource<int> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ReportExecutionContext context = new(); context.Parameters.Set("Task", gate.Task);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        using CancellationTokenSource source = new();
        Task<object?> calculation = session.EvaluateAsync("await (System.Threading.Tasks.Task<int>)Parameters.Get(\"Task\")", source.Token);
        source.Cancel();
        try { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => calculation); }
        finally { gate.TrySetResult(1); }
        Assert.Throws<ObjectDisposedException>(() => session.Evaluate("1 + 2"));
    }

    /// <summary>未授权与预取消都先于初始化副作用，释放后的操作明确拒绝。</summary>
    [Fact]
    public async Task PermissionCancellationAndDisposalAreChecked()
    {
        var engine = new CSharpReportScriptEngine();
        await Assert.ThrowsAsync<ReportScriptException>(() => engine.CreateSessionAsync("throw new System.Exception();", new()));
        using CancellationTokenSource source = new(); source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.CreateSessionAsync("throw new System.Exception();", new() { AllowScriptExecution = true }, source.Token));
        var session = await CreateAsync(""); session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.Evaluate("1 + 2"));
    }

    private static Task<CSharpReportScriptSession> CreateAsync(string script)
        => new CSharpReportScriptEngine().CreateSessionAsync(script, new() { AllowScriptExecution = true });
}

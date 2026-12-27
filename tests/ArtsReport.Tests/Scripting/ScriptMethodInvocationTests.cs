using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>脚本方法真实参数、重载与活动报表回归，不执行任何外部输入代码或设备动作。</summary>
public sealed class ScriptMethodInvocationTests
{
    /// <summary>私有方法共享初始化计数，精确Decimal原值不经字符串转换。</summary>
    [Fact]
    public async Task PrivateMethodsUseLiveVariablesAndDecimalArguments()
    {
        using var session = await CreateAsync("private int count = 0; private decimal Total(decimal q, decimal price) { count++; return q * price; }");
        Assert.Equal(37.0368m, session.InvokeMethod("Total", [3m, 12.3456m]));
        Assert.Equal(37.0368m, session.InvokeMethod("Total", [3m, 12.3456m]));
        Assert.Equal(2, session.Evaluate("count"));
    }

    /// <summary>同一缓存调用按当前参数类型选择重载，null仍为null，object引用身份保持。</summary>
    [Fact]
    public async Task OverloadsNullAndObjectIdentityArePreserved()
    {
        using var session = await CreateAsync("string Kind(int value) => \"integer\"; string Kind(string value) => value ?? \"null\"; object Echo(object value) => value;");
        Assert.Equal("integer", session.InvokeMethod("Kind", [1]));
        Assert.Equal("text", session.InvokeMethod("Kind", ["text"]));
        Assert.Equal("null", session.InvokeMethod("Kind", [null]));
        object value = new(); Assert.Same(value, session.InvokeMethod("Echo", [value]));
        Assert.Null(session.InvokeMethod("Echo", [null]));
    }

    /// <summary>业务文本中的引号/换行/代码外观仅作为值，void与无参方法正常返回。</summary>
    [Fact]
    public async Task ArgumentsNeverBecomeCodeAndVoidReturnsNull()
    {
        using var session = await CreateAsync("string Echo(string value) => value; int count = 0; void Increment() { count++; } int @event() => count;");
        const string payload = "\"); throw new System.Exception(); //\n中文";
        Assert.Equal(payload, session.InvokeMethod("Echo", [payload]));
        Assert.Null(session.InvokeMethod("Increment", null));
        Assert.Equal(1, session.InvokeMethod("event", []));
    }

    /// <summary>void/有返回值的混合重载按参数选择，void方法副作用必须恰好执行一次。</summary>
    [Fact]
    public async Task VoidAndValueOverloadsExecuteOnlyOnce()
    {
        using var session = await CreateAsync("int count = 0; void Set(int x) { count += x; } string Set(string text) { count++; return text; }");
        Assert.Null(session.InvokeMethod("Set", [3])); Assert.Equal(3, session.Evaluate("count"));
        Assert.Equal("text", session.InvokeMethod("Set", ["text"])); Assert.Equal(4, session.Evaluate("count"));
    }

    /// <summary>ref/out回写，普通params与可选参数按CLR绑定而不改变调用方输入数组。</summary>
    [Fact]
    public async Task ReferenceOutputOptionalAndParamArrayArgumentsWork()
    {
        using var session = await CreateAsync("void Change(ref int value, out string text) { value++; text = \"ok\"; } int Sum(int initial = 7, params int[] values) => initial + values.Sum();");
        object?[] changed = [3, null]; Assert.Null(session.InvokeMethod("Change", changed));
        Assert.Equal(4, changed[0]); Assert.Equal("ok", changed[1]);
        Assert.Equal(7, session.InvokeMethod("Sum", []));
        object?[] values = [10, 2, 3]; Assert.Equal(15, session.InvokeMethod("Sum", values));
        Assert.Equal(new object?[] { 10, 2, 3 }, values);
    }

    /// <summary>初始化锚点不破坏using或原返回值，Task方法返回其Task供调用方显式等待。</summary>
    [Fact]
    public async Task OriginalReturnValueAndTaskResultsArePreserved()
    {
        Assert.Equal(42, await new CSharpReportScriptEngine().ExecuteAsync("using System; return 42;", new() { AllowScriptExecution = true }));
        using var session = await CreateAsync("System.Threading.Tasks.Task<int> Later(int value) => System.Threading.Tasks.Task.FromResult(value + 1);");
        var task = Assert.IsAssignableFrom<Task<int>>(session.InvokeMethod("Later", [41])); Assert.Equal(42, await task);
    }

    /// <summary>非法名称不编译，方法/类型不匹配与用户异常明确失败，参数帧在错误后还原。</summary>
    [Fact]
    public async Task ErrorsDoNotLeakPreviousArgumentFrame()
    {
        using var session = await CreateAsync("string Echo(string text) => text; int Fail(int x) { throw new System.InvalidOperationException(\"业务失败\"); }");
        Assert.Throws<ArgumentException>(() => session.InvokeMethod("Echo(); Bad", ["unsafe"]));
        Assert.Throws<ReportScriptException>(() => session.InvokeMethod("Missing", []));
        Assert.Throws<ReportScriptException>(() => session.InvokeMethod("Fail", [1]));
        Assert.Equal("next", session.InvokeMethod("Echo", ["next"]));
        Assert.Equal("after-error", session.InvokeMethod("Echo", ["after-error"]));
    }

    /// <summary>预取消不执行方法，释放后入口拒绝，不能借用旧实例。</summary>
    [Fact]
    public async Task CancellationAndDisposalAreCheckedBeforeInvocation()
    {
        var session = await CreateAsync("int count = 0; void Increment() { count++; }");
        using CancellationTokenSource source = new(); source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => session.InvokeMethod("Increment", [], source.Token));
        Assert.Equal(0, session.Evaluate("count")); session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.InvokeMethod("Increment", []));
    }

    /// <summary>报表门面方法与Calc访问同一实例，嵌套调用使用各自参数帧。</summary>
    [Fact]
    public async Task ReportFacadeAndNestedInvocationsShareOneInstance()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[]}]}", "methods.json");
        report.Document.ScriptCode = """
            int count = 0;
            decimal Total(decimal q, decimal price) { count++; return q * price; }
            decimal Nested(decimal q) { return (decimal)Report.InvokeMethod("Total", new object[] { q, 12.3456m }); }
            """;
        Assert.Null(report.InvokeMethod("Total", [3m, 12.3456m]));
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) =>
        {
            Assert.Equal(37.0368m, report.InvokeMethod("Nested", [3m]));
            Assert.Equal(1, report.Calc("count"));
            Assert.Equal(49.3824m, report.InvokeMethod("Nested", [4m]));
            Assert.Equal(2, report.Calc("count"));
        };
        await report.PrepareAsync(); Assert.Equal(37.0368m, report.InvokeMethod("Total", [3m, 12.3456m]));
    }

    /// <summary>方法请求Abort后不得返回一个表面成功值；仅协作检查，不声称强杀方法。</summary>
    [Fact]
    public async Task AbortDuringMethodDoesNotPublishSuccessfulReturnValue()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{\"bands\":[]}]}", "methods.json");
        report.Document.ScriptCode = "int Stop() { Report.Abort(); return 99; }"; report.AllowScriptExecution = true;
        report.StartReport += (_, _) => Assert.ThrowsAny<OperationCanceledException>(() => report.InvokeMethod("Stop", []));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync());
        Assert.True(report.Aborted); Assert.False(report.IsPrepared); Assert.False(report.IsRunning);
    }

    private static Task<CSharpReportScriptSession> CreateAsync(string code)
        => new CSharpReportScriptEngine().CreateSessionAsync(code, new() { AllowScriptExecution = true });
}

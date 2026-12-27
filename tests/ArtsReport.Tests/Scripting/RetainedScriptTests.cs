using ArtsReport.Tests.Fixtures;
using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>已编译实例空闲方法、桥权限期与释放回归；纯内存，不打开窗口、连接外部系统或打印。</summary>
[Collection(nameof(ScriptTimingCollection))]
public sealed class RetainedScriptTests
{
    private const string Template = """{"parameters":[{"name":"Caption","defaultValue":"默认"}],"pages":[{"bands":[{"kind":"ReportTitle","height":10}]}]}""";

    /// <summary>成功后保留原字段，同步嵌套调用不重新初始化，Calc仍只能在运行期使用。</summary>
    [Fact]
    public async Task IdleMethodsRetainSameInstanceAndCanUseHost()
    {
        using Report report = await CreateAsync("int count; int Next() { Report.SetParameterValue(\"Count\", ++count); return count; } int Nested() => (int)Report.InvokeMethod(\"Next\", null); bool Running() => Report.IsRunning; object CalcIdle() => Report.Calc(\"1+2\");");
        report.StartReport += (_, _) => Assert.Equal(1, report.InvokeMethod("Next", []));
        await report.PrepareAsync();
        Assert.Equal(2, report.InvokeMethod("Nested", [])); Assert.Equal(3, report.InvokeMethod("Next", []));
        Assert.Equal(3, report.GetParameterValue("Count")); Assert.Equal(false, report.InvokeMethod("Running", [])); Assert.Null(report.InvokeMethod("CalcIdle", []));
        await report.PrepareAsync(); Assert.Equal(2, report.InvokeMethod("Next", []));
    }

    /// <summary>撤销授权/Clear/换模板均释放旧实例，旧授权不因再次设置true自动编译。</summary>
    [Theory]
    [InlineData("revoke")]
    [InlineData("clear")]
    [InlineData("load")]
    public async Task TemplateLifetimeInvalidatesRetainedInstance(string action)
    {
        using Report report = await CreateAsync("int Read() => 7;"); await report.PrepareAsync(); Assert.Equal(7, report.InvokeMethod("Read", []));
        if (action == "clear") report.Clear();
        else if (action == "load") await report.LoadContentAsync(Template, "new.json");
        else report.AllowScriptExecution = false;
        Assert.False(report.AllowScriptExecution); Assert.Null(report.InvokeMethod("Read", []));
        report.AllowScriptExecution = true; Assert.Null(report.InvokeMethod("Read", []));
    }

    /// <summary>坏准备/预取消不得留下上次实例被当作当前脚本，原准备快照也失效。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPreparationRetiresOldCompiledState(bool cancel)
    {
        using Report report = await CreateAsync("int Read() => 7;"); await report.PrepareAsync();
        if (cancel)
        {
            using CancellationTokenSource cancelled = new(); cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(cancelled.Token));
        }
        else
        {
            report.Document.ScriptCode = "not C#";
            await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
        }
        Assert.Null(report.InvokeMethod("Read", [])); Assert.False(report.IsPrepared);
    }

    /// <summary>每次调用独立桥，返回的同步桥立即失效，不复活准备或上一次调用保存的桥。</summary>
    [Fact]
    public async Task EachIdleInvocationUsesAnExpiringHostLease()
    {
        using Report report = await CreateAsync("object Bridge() => Report; object Read(string name) => Report.GetParameterValue(name);");
        await report.PrepareAsync();
        IReportScriptHost bridge = Assert.IsAssignableFrom<IReportScriptHost>(report.InvokeMethod("Bridge", []));
        Assert.Throws<InvalidOperationException>(() => bridge.SetParameterValue("Late", true));
        report.SetParameterValue("Caption", "新参数"); Assert.Equal("新参数", report.InvokeMethod("Read", ["Caption"]));
        Assert.Throws<InvalidOperationException>(() => bridge.GetParameterValue("Caption")); Assert.Null(report.GetParameterValue("Late"));
    }

    /// <summary>原Task身份/类型保留，未完成时禁止下一次调用/准备/换模板；完成后不再持有桥权限。</summary>
    [Fact]
    public async Task RawTaskOwnsIdleScopeUntilCompletion()
    {
        using Report report = await CreateAsync("object Bridge() => Report; System.Threading.Tasks.Task<int> EchoTask(System.Threading.Tasks.Task<int> task) { Report.SetParameterValue(\"Bridge\", Report); return task; } int Read() => 7;");
        await report.PrepareAsync(); TaskCompletionSource<int> signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Assert.Same(signal.Task, report.InvokeMethod("EchoTask", [signal.Task]));
            IReportScriptHost bridge = Assert.IsAssignableFrom<IReportScriptHost>(report.GetParameterValue("Bridge"));
            Assert.False(bridge.IsRunning);
            Assert.Throws<InvalidOperationException>(() => report.InvokeMethod("Read", []));
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadContentAsync(Template, "new.json"));
            Assert.Throws<InvalidOperationException>(() => report.Clear());
            signal.SetResult(42); Assert.Equal(42, await signal.Task);
            Assert.Throws<InvalidOperationException>(() => bridge.SetParameterValue("Late", true));
            Assert.Equal(7, report.InvokeMethod("Read", []));
        }
        finally { signal.TrySetResult(42); }
    }

    /// <summary>真实异步方法完成前可访问桥，完成后直接Parameters写入可读，下一次调用不丢值。</summary>
    [Fact]
    public async Task AsyncMethodCanWriteParametersAndContinueWithNextCall()
    {
        using Report report = await CreateAsync("async System.Threading.Tasks.Task<decimal> Later(System.Threading.Tasks.Task signal) { await signal; Parameters.Set(\"Amount\", 37.0368m); Report.SetParameterValue(\"ViaHost\", 9); return 37.0368m; } int Read() => (int)Report.GetParameterValue(\"ViaHost\");");
        await report.PrepareAsync(); TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<decimal> task = Assert.IsAssignableFrom<Task<decimal>>(report.InvokeMethod("Later", [signal.Task]));
        signal.SetResult(); Assert.Equal(37.0368m, await task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(37.0368m, report.GetParameterValue("Amount")); Assert.Equal(9, report.InvokeMethod("Read", []));
    }

    /// <summary>释放未完成Task的实例立即撤销桥，用户代码恢复后不能写宿主；不强杀Task。</summary>
    [Fact]
    public async Task DisposeRevokesPendingTaskHost()
    {
        using Report report = await CreateAsync("async System.Threading.Tasks.Task Later(System.Threading.Tasks.Task signal) { await signal; Report.SetParameterValue(\"Late\", true); }");
        await report.PrepareAsync(); TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task task = Assert.IsAssignableFrom<Task>(report.InvokeMethod("Later", [signal.Task]));
        report.Dispose(); signal.SetResult();
        await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        Assert.Throws<ObjectDisposedException>(() => report.InvokeMethod("Later", [Task.CompletedTask]));
    }

    /// <summary>失败调用仍撤销本次桥，但不丢失可继续使用的已编译字段。</summary>
    [Fact]
    public async Task FailedIdleCallDoesNotPoisonUnrelatedLaterCalls()
    {
        using Report report = await CreateAsync("int count; void Fail() { Parameters.Set(\"Bridge\", Report); count++; throw new Exception(\"业务失败\"); } int Read() => count;");
        await report.PrepareAsync(); Assert.Throws<ReportScriptException>(() => report.InvokeMethod("Fail", []));
        IReportScriptHost bridge = Assert.IsAssignableFrom<IReportScriptHost>(report.GetParameterValue("Bridge"));
        Assert.Throws<InvalidOperationException>(() => bridge.SetParameterValue("Late", true)); Assert.Equal(1, report.InvokeMethod("Read", []));
    }

    /// <summary>异步方法直接写参数后不先读取即切换生命周期，运行覆盖仍须保留；未改默认值不固化。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AsyncParametersSurviveRevokeOrSuccessfulTemplateReplacement(bool replace)
    {
        using Report report = await CreateAsync("async System.Threading.Tasks.Task Write(System.Threading.Tasks.Task signal) { await signal; Parameters.Set(\"Amount\", 37.0368m); Parameters.Set(\"ExplicitNull\", null); }");
        await report.PrepareAsync(); TaskCompletionSource signal = new();
        Task task = await ConcurrentTestControl.RunOnHostThreadAsync(() =>
        {
            Task pending = Assert.IsAssignableFrom<Task>(report.InvokeMethod("Write", [signal.Task]));
            Assert.False(pending.IsCompleted); signal.SetResult(); return pending;
        });
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        // 关键断言：前面不能调用GetParameterValue，否则读取入口的同步会掩盖生命周期切换丢值。
        if (replace) await report.LoadContentAsync(Template, "replacement.json"); else report.AllowScriptExecution = false;
        Assert.Equal(37.0368m, report.GetParameterValue("Amount"));
        report.Document.Parameters.Add(new() { Name = "ExplicitNull", DefaultValue = "不能回退到此默认值" });
        Assert.Null(report.GetParameterValue("ExplicitNull"));
        report.GetParameter("Caption")!.DefaultValue = "新默认";
        Assert.Equal("新默认", report.GetParameterValue("Caption")); Assert.False(report.AllowScriptExecution);
    }

    private static async Task<Report> CreateAsync(string script)
    {
        Report report = await Report.FromStringAsync(Template); report.Document.ScriptCode = script; report.AllowScriptExecution = true; return report;
    }

    /// <summary>空闲上下文不冻结未改默认值，方法读取最新参数，坏模板加载不替换旧编译实例。</summary>
    [Fact]
    public async Task CurrentDefaultsAndFailedLoadPreserveCorrectInstance()
    {
        using Report report = await CreateAsync("object Read() => Report.GetParameterValue(\"Caption\");");
        await report.PrepareAsync(); report.GetParameter("Caption")!.DefaultValue = "新默认";
        Assert.Equal("新默认", report.GetParameterValue("Caption")); Assert.Equal("新默认", report.InvokeMethod("Read", []));
        await Assert.ThrowsAsync<ArtsReport.Serialization.ReportTemplateSerializationException>(() => report.LoadContentAsync("bad", "bad.json"));
        Assert.True(report.AllowScriptExecution); Assert.Equal("新默认", report.InvokeMethod("Read", []));
    }

    /// <summary>同步方法仍在执行时拒绝另一线程调用或新准备，不偷换桥；不依赖超短等待判断时序。</summary>
    [Fact]
    public async Task SynchronousInvocationExcludesConcurrentPreparationAndInvocation()
    {
        using Report report = await CreateAsync("int Block(Func<int> callback) => callback(); int Read() => 7;");
        await report.PrepareAsync(); using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        Task<object?> call = Task.Factory.StartNew(() => report.InvokeMethod("Block", [(Func<int>)(() =>
        {
            entered.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("测试释放超时。"); return 9;
        })]), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await ConcurrentTestControl.RunAsync(entered, release, async () =>
        {
            Assert.False(call.IsCompleted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
            Assert.Throws<InvalidOperationException>(() => report.InvokeMethod("Read", []));
            Assert.Throws<InvalidOperationException>(() => report.AllowScriptExecution = false);
        });
        Assert.Equal(9, await call.WaitAsync(TimeSpan.FromSeconds(10))); Assert.Equal(7, report.InvokeMethod("Read", []));
    }
}

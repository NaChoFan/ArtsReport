using ArtsReport.Tests.Fixtures;
using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>公开On生命周期入口、原事件参数和已编译脚本分派回归；不打开窗口或打印。</summary>
public sealed class ReportOnEventTests
{
    private const string Template = """{"pages":[{"bands":[]}]}""";
    private const string Script = """
        int count;
        void Begin(object sender, EventArgs e) { count++; Parameters.Set("StartArgs", e); Parameters.Set("StartSender", sender); }
        void End(object sender, EventArgs e) { count++; Parameters.Set("EndArgs", e); Parameters.Set("EndRunning", Report.IsRunning); if (Parameters.Get("FailFinish") is true) throw new InvalidOperationException("脚本清理失败"); }
        System.Threading.Tasks.Task EchoTask(System.Threading.Tasks.Task task) => task;
        int Read() => count;
        """;

    /// <summary>无模板也可分派宿主事件，保留原sender/args；重复开始/结束仍明确分派，不伪造准备结果。</summary>
    [Fact]
    public void HostOnlyDispatchPreservesArgumentsAndStateWithoutLoading()
    {
        using Report report = new(); EventArgs args = new(); int starts = 0, ends = 0;
        report.StartReport += (sender, e) => { Assert.Same(report, sender); Assert.Same(args, e); Assert.True(report.IsRunning); starts++; };
        report.FinishReport += (sender, e) => { Assert.Same(report, sender); Assert.Same(args, e); Assert.False(report.IsRunning); ends++; };
        report.OnStartReport(args); report.OnStartReport(args); Assert.True(report.IsRunning);
        report.OnFinishReport(args); report.OnFinishReport(args); Assert.False(report.IsRunning); Assert.False(report.IsPrepared);
        Assert.Equal(2, starts); Assert.Equal(2, ends);
    }

    /// <summary>三格式成功准备的同实例脚本在手动On调用继续执行，Calc在手动运行期能访问原字段与宿主。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task NamedEventsSharePreparedInstanceAndOriginalArguments(string extension)
    {
        using Report seed = await CreateAsync(); string file = "on." + extension;
        using Report report = await Report.FromStringAsync(await seed.SaveContentAsync(file), file);
        report.AllowScriptExecution = true; await report.PrepareAsync(); Assert.Equal(2, report.InvokeMethod("Read", []));
        object prepared = report.PreparedPages!; EventArgs args = new();
        report.OnStartReport(args); Assert.True(report.IsRunning); Assert.Equal(3, report.Calc("count"));
        Assert.Same(args, report.Calc("Report.GetParameterValue(\"StartArgs\")")); Assert.Same(report, report.GetParameterValue("StartSender"));
        report.OnFinishReport(args); Assert.False(report.IsRunning); Assert.Null(report.Calc("count"));
        Assert.Equal(4, report.InvokeMethod("Read", [])); Assert.Same(args, report.GetParameterValue("EndArgs")); Assert.Equal(false, report.GetParameterValue("EndRunning"));
        Assert.Same(prepared, report.PreparedPages);
    }

    /// <summary>手动事件不暗中编译模板或授予权限，包括宿主设true但从未Prepare的情况。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninitializedScriptsAreNeverAutoExecuted(bool approved)
    {
        using Report report = await Report.FromStringAsync(Template); report.AllowScriptExecution = approved;
        report.Document.ScriptCode = "Report.SetParameterValue(\"Executed\", true); not valid C#";
        report.StartReportEvent = "Begin"; report.FinishReportEvent = "End";
        int starts = 0, finishes = 0; report.StartReport += (_, _) => starts++; report.FinishReport += (_, _) => finishes++;
        report.OnStartReport(EventArgs.Empty); report.OnFinishReport(EventArgs.Empty);
        Assert.Equal(1, starts); Assert.Equal(1, finishes); Assert.Null(report.GetParameterValue("Executed")); Assert.False(report.IsPrepared);
    }

    /// <summary>开始异常保持原异常，不自动再次结束或吞掉，状态恢复、短期桥失效，已编译实例仍可显式调用。</summary>
    [Fact]
    public async Task FailedStandaloneStartDoesNotLeaveAnActiveHostBridge()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync();
        IReportScriptHost? bridge = null; InvalidOperationException failure = new("宿主开始失败"); int later = 0;
        report.StartReport += (_, _) => { bridge = (IReportScriptHost)report.Calc("Report")!; throw failure; };
        report.StartReport += (_, _) => later++;
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => report.OnStartReport(new())));
        Assert.Equal(0, later); Assert.False(report.IsRunning); Assert.True(report.IsPrepared); Assert.Equal(2, report.InvokeMethod("Read", []));
        Assert.Throws<InvalidOperationException>(() => bridge!.SetParameterValue("Late", true));
    }

    /// <summary>结束分派复用全部清理规则：多个宿主失败不跳过脚本，原参数和全部异常保留。</summary>
    [Fact]
    public async Task FinishAggregatesAllHostAndScriptErrors()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync(); EventArgs args = new();
        report.Document.ScriptCode = "编辑模板不重编译"; // 手动分派仍使用已准备的实例，不重放新正文。
        report.SetParameterValue("FailFinish", true);
        report.FinishReport += (_, e) => { Assert.Same(args, e); throw new InvalidOperationException("A"); };
        report.FinishReport += (_, e) => { Assert.Same(args, e); throw new ArgumentException("B"); };
        AggregateException error = Assert.Throws<AggregateException>(() => report.OnFinishReport(args));
        Assert.Equal(3, error.Flatten().InnerExceptions.Count); Assert.Same(args, report.GetParameterValue("EndArgs")); Assert.Equal(3, report.InvokeMethod("Read", [])); Assert.False(report.IsRunning);
    }

    /// <summary>事件分派拒绝并发准备/模板清理/重新进入On，原状态不被嵌套失败偷换。</summary>
    [Fact]
    public async Task StandaloneEventRejectsReentrantMutationsEvenWithoutScript()
    {
        using Report report = await Report.FromStringAsync(Template); Task? nested = null;
        report.StartReport += (_, _) =>
        {
            Assert.Throws<InvalidOperationException>(() => report.OnFinishReport(EventArgs.Empty));
            Assert.Throws<InvalidOperationException>(() => report.Clear());
            Assert.Throws<InvalidOperationException>(() => report.AllowScriptExecution = true);
            nested = report.PrepareAsync(); Assert.True(report.IsRunning);
        };
        report.OnStartReport(EventArgs.Empty); await Assert.ThrowsAsync<InvalidOperationException>(() => nested!);
        report.OnFinishReport(EventArgs.Empty); report.Clear(); Assert.False(report.IsRunning);
    }

    /// <summary>正在Prepare时外部On入口不得提前置结束状态，准备引擎自己的分派保持一次开始/结束。</summary>
    [Fact]
    public async Task PublicOnCannotInterleaveWithPreparation()
    {
        using Report report = await CreateAsync(); int starts = 0, finishes = 0;
        report.StartReport += (_, _) => { starts++; Assert.Throws<InvalidOperationException>(() => report.OnFinishReport(EventArgs.Empty)); Assert.True(report.IsRunning); };
        report.FinishReport += (_, _) => finishes++;
        await report.PrepareAsync(); Assert.Equal(1, starts); Assert.Equal(1, finishes); Assert.Equal(2, report.InvokeMethod("Read", []));
    }

    /// <summary>手动运行期真正异步Calc有独占上下文，等待期间OnFinish拒绝，等待完成后可正常结束。</summary>
    [Fact]
    public async Task ManualRunningSupportsRealAsyncCalcWithoutContextInterleaving()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode += "\nasync System.Threading.Tasks.Task<int> WaitForValue(System.Threading.Tasks.Task<int> signal, Action entered) { entered(); return await signal; }";
        await report.PrepareAsync(); report.OnStartReport(EventArgs.Empty);
        TaskCompletionSource<int> signal = new();
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim controlled = new();
        report.SetParameterValue("Signal", signal.Task); report.SetParameterValue("Entered", (Action)(() => entered.Set()));
        // 在真实无UI宿主线程发起，脚本await不继承xUnit的并发同步上下文；信号证明它已进入受测等待。
        Task<object?> calculation = Task.Factory.StartNew(() => report.CalcAsync("await WaitForValue((System.Threading.Tasks.Task<int>)Parameters.Get(\"Signal\"), (Action)Parameters.Get(\"Entered\"))"),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        await ConcurrentTestControl.RunAsync(entered, controlled, () =>
        {
            try { Assert.False(calculation.IsCompleted); Assert.Throws<InvalidOperationException>(() => report.OnFinishReport(EventArgs.Empty)); Assert.True(report.IsRunning); }
            finally { signal.TrySetResult(42); }
            return Task.CompletedTask;
        });
        Assert.Equal(42, await calculation.WaitAsync(TimeSpan.FromSeconds(10))); report.OnFinishReport(EventArgs.Empty); Assert.False(report.IsRunning);
    }

    /// <summary>同步事件遗留Task明确失败，桥不延长到任务完成；任务结束后实例门禁可恢复。</summary>
    [Fact]
    public async Task StandaloneStartRejectsUnawaitedTaskAndRevokesItsBridge()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync();
        report.Document.ScriptCode = ""; // 仍使用已编译的Begin/End/Read，而不是重编译修改后的模板。
        TaskCompletionSource<int> signal = new(TaskCreationOptions.RunContinuationsAsynchronously); IReportScriptHost? bridge = null;
        report.StartReport += (_, _) => { bridge = (IReportScriptHost)report.Calc("Report")!; report.Calc("Parameters.Get(\"Pending\")"); };
        report.SetParameterValue("Pending", signal.Task);
        try
        {
            Assert.Throws<ReportScriptException>(() => report.OnStartReport(EventArgs.Empty)); Assert.False(report.IsRunning);
            Assert.Throws<InvalidOperationException>(() => bridge!.SetParameterValue("Late", true));
        }
        finally { signal.TrySetResult(1); }
        await signal.Task; Assert.Equal(2, report.InvokeMethod("Read", []));
        report.OnFinishReport(EventArgs.Empty); Assert.False(report.IsRunning);
    }

    /// <summary>宿主结束遗留Task时先拒绝进入命名脚本，不能让两个共享实例提交交错。</summary>
    [Fact]
    public async Task PendingHostFinishTaskPreventsNamedFinishFromStarting()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync();
        TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        report.FinishReport += (_, _) => report.InvokeMethod("EchoTask", [signal.Task]);
        try { Assert.Throws<ReportScriptException>(() => report.OnFinishReport(EventArgs.Empty)); }
        finally { signal.TrySetResult(); }
        await signal.Task; Assert.Equal(2, report.InvokeMethod("Read", [])); Assert.False(report.IsRunning);
    }

    /// <summary>参数错误和已释放实例在分派前拒绝，不改变状态或执行宿主回调。</summary>
    [Fact]
    public void InvalidArgumentsAndDisposedInstanceDoNotDispatch()
    {
        using Report report = new(); int starts = 0; report.StartReport += (_, _) => starts++;
        Assert.Throws<ArgumentNullException>(() => report.OnStartReport(null!)); Assert.False(report.IsRunning); Assert.Equal(0, starts);
        report.Dispose(); Assert.Throws<ObjectDisposedException>(() => report.OnFinishReport(EventArgs.Empty));
    }

    /// <summary>标准脚本桥也有真实On入口，但不能从正在分派的事件重入，不以缺少方法或空实现冒充保护。</summary>
    [Fact]
    public async Task ScriptBridgeExposesOnMethodsWithRealReentryGuard()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode += "\nvoid Reenter() { Report.OnFinishReport(EventArgs.Empty); }";
        await report.PrepareAsync();
        report.StartReport += (_, _) => Assert.Throws<ReportScriptException>(() => report.InvokeMethod("Reenter", []));
        report.OnStartReport(EventArgs.Empty); Assert.True(report.IsRunning);
        report.OnFinishReport(EventArgs.Empty); Assert.False(report.IsRunning);
    }

    /// <summary>手动CalcAsync被取消后会话不能复用，但仍须允许公开结束事件执行宿主资源清理。</summary>
    [Fact]
    public async Task CancelledManualCalcDoesNotBlockHostFinishCleanup()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync(); report.OnStartReport(EventArgs.Empty);
        TaskCompletionSource<int> signal = new(TaskCreationOptions.RunContinuationsAsynchronously); report.SetParameterValue("Signal", signal.Task);
        using CancellationTokenSource cancellation = new();
        Task<object?> calculation = report.CalcAsync("await (System.Threading.Tasks.Task<int>)Parameters.Get(\"Signal\")", cancellation.Token);
        cancellation.Cancel();
        try { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => calculation); }
        finally { signal.TrySetResult(42); }
        int finished = 0; report.FinishReport += (_, _) => finished++;
        report.OnFinishReport(EventArgs.Empty);
        Assert.Equal(1, finished); Assert.False(report.IsRunning); Assert.Null(report.InvokeMethod("Read", []));
    }

    private static async Task<Report> CreateAsync()
    {
        Report report = await Report.FromStringAsync(Template); report.Document.ScriptCode = Script;
        report.StartReportEvent = "Begin"; report.FinishReportEvent = "End"; report.AllowScriptExecution = true; return report;
    }
}

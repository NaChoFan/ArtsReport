using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Integration;

/// <summary>业务Report的活动脚本上下文/字段/参数与生命周期回归，不启动窗口或打印。</summary>
[Collection(nameof(ScriptTimingCollection))]
public sealed class ReportCalcTests
{
    private const string Template = """
        {"parameters":[{"name":"Caption","defaultValue":"默认"}],"dataSources":[{"name":"Items","kind":"Object","fields":[{"name":"Qty","dataType":"Decimal"},{"name":"Price","dataType":"Decimal"}]}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Amount","width":100,"height":10,"expression":"[Fields.Price]"}]}]}]}
        """;

    /// <summary>默认不执行模板脚本；空闲Calc为null，运行期间未授权明确拒绝，状态在结束事件前复位。</summary>
    [Fact]
    public async Task ScriptRequiresExplicitPerTemplateApproval()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "throw new System.Exception(\"不得默认执行\");";
        Assert.Null(report.Calc("1 + 2")); Assert.Null(await report.CalcAsync("1 + 2"));
        Assert.False(report.AllowScriptExecution); Assert.False(report.IsRunning);
        report.StartReport += (_, _) => { Assert.True(report.IsRunning); Assert.Throws<ReportScriptException>(() => report.Calc("1 + 2")); };
        report.FinishReport += (_, _) => { Assert.False(report.IsRunning); Assert.Null(report.Calc("1 + 2")); };
        await report.PrepareAsync(); Assert.True(report.IsPrepared);
    }

    /// <summary>开始事件可计算同一实例变量/方法；每次Prepare重新初始化，CalcAsync即时表达式能消费同一状态。</summary>
    [Fact]
    public async Task CalcSharesStateWithinRunAndResetsBetweenRuns()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "int count = 0; int Next() { return ++count; }";
        report.AllowScriptExecution = true; List<int> values = []; Task<object?>? pending = null;
        report.StartReport += (_, _) =>
        {
            values.Add(Assert.IsType<int>(report.Calc("Next()")));
            values.Add(Assert.IsType<int>(report.Calc("Next()")));
            pending = report.CalcAsync("count"); Assert.True(pending.IsCompletedSuccessfully);
        };
        await report.PrepareAsync(); Assert.Equal(2, await pending!);
        await report.PrepareAsync(); Assert.Equal(new[] { 1, 2, 1, 2 }, values);
        Assert.False(report.IsRunning); Assert.Null(report.Calc("count"));
    }

    /// <summary>布局真实逐行执行宿主方法，Decimal不经double丢精度；准备结果导出不重跑脚本。</summary>
    [Theory]
    [InlineData("LineAmount([Fields.Qty], [Fields.Price])")]
    [InlineData("LineAmount(Items.Qty, Items.Price)")]
    [InlineData("LineAmount([Items.Qty], [Items.Price])")]
    public async Task LayoutCallsScriptWithActualTypedRows(string expression)
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "decimal LineAmount(decimal q, decimal price) { return q * price; }";
        ((TextObject)report.Document.Pages[0].Bands[0].Components[0]).Expression = expression;
        report.AllowScriptExecution = true; int starts = 0; report.StartReport += (_, _) => starts++;
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("37.0368", html); Assert.Equal(1, starts);
        await report.RenderPreparedAsync(RenderFormat.Pdf); Assert.Equal(1, starts);
    }

    /// <summary>初始化和开始事件的参数修改互通；不改默认值，也不将未修改默认值固化成运行覆盖。</summary>
    [Fact]
    public async Task ScriptParameterChangesReachLayoutAndDefaultsRemainLive()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "Parameters.Set(\"FromScript\", 7m); Report.SetParameterValue(\"FromHost\", 3m);";
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) =>
        {
            Assert.Equal(7m, report.GetParameterValue("FromScript"));
            Assert.Equal(7m, report.GetVariableValue("FromScript")); Assert.Null(report.GetVariableValue("missing"));
            Assert.Equal(3m, report.Calc("Parameters.FromHost"));
            report.SetParameterValue("Qty", 2m);
            Assert.Equal(14m, report.Calc("Parameters.FromScript * Parameters.Qty"));
            report.Calc("Parameters.Set(\"FromScript\", 9m)");
            Assert.Equal(9m, report.GetParameterValue("FromScript"));
        };
        await report.PrepareAsync();
        Assert.Equal("默认", report.GetParameterValue("Caption"));
        report.Document.FindParameter("Caption")!.DefaultValue = "新默认";
        await report.PrepareAsync(); Assert.Equal("新默认", report.GetParameterValue("Caption"));
    }

    /// <summary>坏表达式失败并清除准备快照，运行状态复位，不能把代码原文作为成功输出。</summary>
    [Fact]
    public async Task FailedCalcInvalidatesPreparedResultAndFinishes()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync();
        report.AllowScriptExecution = true; int finishes = 0;
        report.StartReport += (_, _) => report.Calc("UnknownBusinessMethod()");
        report.FinishReport += (_, _) => { finishes++; Assert.False(report.IsRunning); Assert.False(report.IsPrepared); };
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
        Assert.Equal(1, finishes); Assert.False(report.Aborted); Assert.False(report.IsPrepared);
    }

    /// <summary>授权不序列化；换模板/Clear撤销，运行中不允许切换授权/模板，避免活动上下文被偷换。</summary>
    [Fact]
    public async Task TemplateChangeAndClearRevokeApproval()
    {
        using Report report = await CreateAsync(); report.AllowScriptExecution = true;
        string saved = await report.SaveContentAsync("approved.json");
        using Report reopened = await Report.FromStringAsync(saved, "approved.json"); Assert.False(reopened.AllowScriptExecution);
        await report.LoadContentAsync(saved, "approved.json"); Assert.False(report.AllowScriptExecution);
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) => Assert.Throws<InvalidOperationException>(() => report.AllowScriptExecution = false);
        await report.PrepareAsync(); report.Clear(); Assert.False(report.AllowScriptExecution);
    }

    /// <summary>脚本方法内再次Calc访问同一私有字段，不拒绝正常同步嵌套。</summary>
    [Fact]
    public async Task ScriptMethodsCanCallNestedSynchronousCalc()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "private decimal rate = 12.3456m; decimal Nested(decimal q) { return q * (decimal)Report.Calc(\"rate\"); }";
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) => { Assert.Null(report.Calc(" ")); Assert.Equal(37.0368m, report.Calc("Nested(3m)")); };
        await report.PrepareAsync();
    }

    /// <summary>真正异步Calc在有效运行期等待；测试用信号固定生命周期，不在事件中async void。</summary>
    [Fact]
    public async Task ReportCalcAsyncWaitsForActualTaskDuringRun()
    {
        using Report report = await CreateAsync(); report.AllowScriptExecution = true;
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> value = new(TaskCreationOptions.RunContinuationsAsynchronously);
        report.SetParameterValue("Task", value.Task);
        using ManualResetEventSlim release = new(false);
        report.StartReport += (_, _) =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("测试运行期释放超时。");
        };
        Task preparation = Task.Run(() => report.PrepareAsync());
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Task<object?> calculation = report.CalcAsync("await (System.Threading.Tasks.Task<int>)Parameters.Get(\"Task\")");
            Assert.False(calculation.IsCompleted); value.SetResult(42);
            Assert.Equal(42, await calculation.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally { value.TrySetResult(42); release.Set(); }
        await preparation.WaitAsync(TimeSpan.FromSeconds(10)); Assert.False(report.IsRunning);
    }

    /// <summary>跨作用域保存的Report桥不能在结束后继续改宿主参数。</summary>
    [Fact]
    public async Task CapturedHostBridgeExpiresAfterRun()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "Parameters.Set(\"SavedHost\", Report);";
        report.AllowScriptExecution = true; await report.PrepareAsync();
        IReportScriptHost host = Assert.IsAssignableFrom<IReportScriptHost>(report.GetParameterValue("SavedHost"));
        Assert.Throws<InvalidOperationException>(() => host.SetParameterValue("Late", 1));
        Assert.Null(report.GetParameterValue("Late"));
    }

    /// <summary>初始化超时后延迟脚本不能通过标准桥写入下一次运行；受控Task最后确实结束。</summary>
    [Fact]
    public async Task InitializationTimeoutRevokesHostBridge()
    {
        using Report report = await CreateAsync();
        TaskCompletionSource<bool> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        report.SetParameterValue("Wait", gate.Task); report.SetParameterValue("Finished", finished);
        report.Document.ScriptCode = """
            Report.SetParameterValue("SavedHost", Report);
            var wait = (System.Threading.Tasks.Task)Parameters.Get("Wait");
            try { await wait; Report.SetParameterValue("Late", 99); }
            finally { ((System.Threading.Tasks.TaskCompletionSource<bool>)Parameters.Get("Finished")).TrySetResult(true); }
            """;
        report.ScriptWaitTimeout = TimeSpan.FromMilliseconds(50); report.AllowScriptExecution = true;
        int starts = 0, finishes = 0; report.StartReport += (_, _) => starts++; report.FinishReport += (_, _) => finishes++;
        try
        {
            ReportScriptException error = await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
            Assert.IsType<TimeoutException>(error.InnerException);
            IReportScriptHost host = Assert.IsAssignableFrom<IReportScriptHost>(report.GetParameterValue("SavedHost"));
            Assert.Throws<InvalidOperationException>(() => host.SetParameterValue("Late", 1));
        }
        finally { gate.TrySetResult(true); }
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(report.GetParameterValue("Late")); Assert.False(report.IsRunning); Assert.False(report.IsPrepared);
        Assert.Equal(0, starts); Assert.Equal(0, finishes); Assert.False(report.Aborted);
    }

    /// <summary>脚本可请求协作中止，开始后结束清理一次，绝不发布旧准备结果。</summary>
    [Fact]
    public async Task ScriptCanAbortThroughHostBridge()
    {
        using Report report = await CreateAsync(); await report.PrepareAsync();
        report.AllowScriptExecution = true; int finishes = 0;
        report.StartReport += (_, _) => report.Calc("Report.Abort()"); report.FinishReport += (_, _) => finishes++;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync());
        Assert.True(report.Aborted); Assert.False(report.IsRunning); Assert.False(report.IsPrepared); Assert.Equal(1, finishes);
    }

    /// <summary>脚本通过FindObject取得原模型，Calc修改真实组件后由同一布局消费，而非复制的占位对象。</summary>
    [Fact]
    public async Task ScriptCanUseActualReportObjects()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "var amount = (TextObject)Report.FindObject(\"Amount\");";
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) =>
        {
            Assert.Equal(100d, report.Calc("amount.Width"));
            Assert.Equal(101d, report.Calc("amount.Width = 101d"));
            Assert.Equal(101d, ((TextObject)report.FindObject("Amount")!).Width);
        };
        await report.PrepareAsync(); Assert.True(report.IsPrepared);
    }

    private static async Task<Report> CreateAsync()
    {
        Report report = await Report.FromStringAsync(Template, "calc.json");
        report.RegisterJsonData("Items", "[{\"Qty\":3,\"Price\":12.3456}]"); return report;
    }
}

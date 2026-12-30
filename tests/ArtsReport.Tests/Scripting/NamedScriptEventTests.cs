using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>原生脚本声明、命名事件与结束作用域回归，数据只在内存，不访问设备或外部系统。</summary>
public sealed class NamedScriptEventTests
{
    private const string Template = """
        {"parameters":[{"name":"Caption"}],"pages":[{"bands":[{"kind":"ReportTitle","height":15,"components":[{"$type":"text","name":"Title","width":100,"height":10,"expression":"[Parameters.Caption]"}]}]}]}
        """;
    private const string ArtsReportHeader = """
        using System;
        using System.Data;
        using ArtsReport;
        namespace ArtsReport.Scripts
        """;
    private const string FastReportHeader = """
        using System;
        using System.Windows.Forms;
        using System.Drawing;
        using System.Data;
        using FastReport;
        using FastReport.Data;
        using FastReport.Dialog;
        using FastReport.Barcode;
        using FastReport.Table;
        using FastReport.Utils;
        namespace FastReport
        """;
    private const string ScriptBody = """
        {
            public class ReportScript
            {
                private int calls = 0;
                private int ReadCalls() { return calls; }
                private void Started(object sender, EventArgs e)
                {
                    calls++;
                    Report.SetParameterValue("Caption", "Script" + calls);
                    Report.SetParameterValue("Sender", sender);
                    Report.SetParameterValue("Order", (string)Report.GetParameterValue("Order") + "-script-start");
                }
                private void Ended(object sender, EventArgs e)
                {
                    calls++;
                    Report.SetParameterValue("FinishRunning", Report.IsRunning);
                    Report.SetParameterValue("FinishCalc", Report.Calc("calls"));
                    Report.SetParameterValue("Calls", calls);
                    Report.SetParameterValue("Order", (string)Report.GetParameterValue("Order") + "-script-finish");
                }
            }
        }
        """;
    private const string NativeScript = FastReportHeader + "\n" + ScriptBody;

    /// <summary>验证两种脚本声明在三种模板中均保留原文，执行时共享实例并按宿主与脚本的约定顺序分派事件。</summary>
    /// <param name="extension">用于选择 JSON、XML 或 FRX 读写器的扩展名。</param>
    /// <param name="header">ArtsReport 默认脚本头或旧 FastReport 模板脚本头。</param>
    /// <returns>完成内存往返、授权执行及 HTML 渲染验证的异步任务。</returns>
    [Theory]
    [InlineData("json", ArtsReportHeader)]
    [InlineData("xml", ArtsReportHeader)]
    [InlineData("frx", ArtsReportHeader)]
    [InlineData("json", FastReportHeader)]
    [InlineData("xml", FastReportHeader)]
    [InlineData("frx", FastReportHeader)]
    public async Task NativeEventsRoundTripAndExecuteInOrder(string extension, string header)
    {
        using Report original = await CreateAsync();
        // 固定输入脚本的换行，避免 Windows 检出源码时给原始字符串引入 CRLF，影响 FRX 的 XML 往返。
        string script = (header + "\n" + ScriptBody).ReplaceLineEndings("\n");
        original.Document.ScriptCode = script;
        original.StartReportEvent = "Started";
        original.FinishReportEvent = "Ended";
        string file = "events." + extension;
        using Report report = await Report.FromStringAsync(await original.SaveContentAsync(file), file);
        Assert.Equal(script, report.Document.ScriptCode);
        Assert.Equal("Started", report.StartReportEvent);
        Assert.Equal("Ended", report.FinishReportEvent);
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) => { Assert.True(report.IsRunning); report.SetParameterValue("Order", "host-start"); };
        report.FinishReport += (_, _) =>
        {
            Assert.False(report.IsRunning); Assert.Equal(1, report.InvokeMethod("ReadCalls", []));
            report.SetParameterValue("Order", (string)report.GetParameterValue("Order")! + "-host-finish");
        };
        await report.PrepareAsync();
        Assert.Equal("host-start-script-start-host-finish-script-finish", report.GetParameterValue("Order"));
        Assert.Same(report, report.GetParameterValue("Sender")); Assert.Equal(2, report.GetParameterValue("Calls"));
        Assert.Equal(false, report.GetParameterValue("FinishRunning")); Assert.Null(report.GetParameterValue("FinishCalc"));
        Assert.Contains("Script1", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content));
        Assert.Equal(script, report.Document.ScriptCode);
        Assert.Equal(2, report.InvokeMethod("ReadCalls", []));
    }

    /// <summary>有命名脚本事件但未授权时明确拒绝，不静默跳过，也不运行初始化。</summary>
    [Fact]
    public async Task NamedEventsCannotGrantTheirOwnPermission()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "Report.SetParameterValue(\"Executed\", true); void Started(object s, EventArgs e) {}";
        report.StartReportEvent = "Started"; int starts = 0; report.StartReport += (_, _) => starts++;
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
        Assert.Null(report.GetParameterValue("Executed")); Assert.Equal(0, starts); Assert.False(report.IsPrepared);
    }

    /// <summary>事件必须同步void(object,EventArgs)，错误签名/异步函数在开始事件之前拒绝。</summary>
    [Theory]
    [InlineData("int Bad(object s, EventArgs e) => 1;")]
    [InlineData("void Bad() {}")]
    [InlineData("async void Bad(object s, EventArgs e) { Report.SetParameterValue(\"Executed\", true); await System.Threading.Tasks.Task.Delay(1); }")]
    [InlineData("System.Threading.Tasks.Task Bad(object s, EventArgs e) => System.Threading.Tasks.Task.CompletedTask;")]
    public async Task InvalidEventSignaturesAreRejectedBeforeDispatch(string script)
    {
        using Report report = await CreateAsync(); report.Document.ScriptCode = script; report.StartReportEvent = "Bad"; report.AllowScriptExecution = true;
        int starts = 0; report.StartReport += (_, _) => starts++;
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
        Assert.Equal(0, starts); Assert.Null(report.GetParameterValue("Executed"));
    }

    /// <summary>准备中止不阻止命名结束清理，清理使用新桥且Calc已不运行。</summary>
    [Fact]
    public async Task AbortedRunStillInvokesFinishWithUncancelledCleanupBridge()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "void Started(object s, EventArgs e) { Report.Abort(); } void Ended(object s, EventArgs e) { Report.SetParameterValue(\"Cleaned\", Report.Aborted && !Report.IsRunning && Report.Calc(\"1 + 2\") == null); }";
        report.StartReportEvent = "Started"; report.FinishReportEvent = "Ended"; report.AllowScriptExecution = true;
        int finishes = 0; report.FinishReport += (_, _) => finishes++;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync());
        Assert.Equal(true, report.GetParameterValue("Cleaned")); Assert.Equal(1, finishes); Assert.True(report.Aborted); Assert.False(report.IsPrepared);
    }

    /// <summary>宿主开始失败仍清理；宿主结束失败也不能阻止后续命名结束方法。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HostFailureDoesNotSkipScriptCleanup(bool failAtStart)
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "void Ended(object s, EventArgs e) { Report.SetParameterValue(\"Cleaned\", true); }";
        report.FinishReportEvent = "Ended"; report.AllowScriptExecution = true;
        InvalidOperationException original = new("宿主失败"); int finishes = 0;
        if (failAtStart) report.StartReport += (_, _) => throw original;
        report.FinishReport += (_, _) => { finishes++; if (!failAtStart) throw original; };
        Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync()));
        Assert.Equal(true, report.GetParameterValue("Cleaned")); Assert.Equal(1, finishes); Assert.False(report.IsPrepared);
    }

    /// <summary>主错误和两类清理错误全部保留，命名结束方法绝不调用两次。</summary>
    [Fact]
    public async Task PrimaryHostAndScriptCleanupErrorsAreAllRetained()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "int count=0; void Ended(object s, EventArgs e) { count++; Report.SetParameterValue(\"CleanCount\", count); throw new InvalidOperationException(\"脚本清理失败\"); }";
        report.FinishReportEvent = "Ended"; report.AllowScriptExecution = true;
        report.StartReport += (_, _) => throw new InvalidOperationException("主错误");
        report.FinishReport += (_, _) => throw new ArgumentException("宿主清理错误");
        var error = await Assert.ThrowsAsync<AggregateException>(() => report.PrepareAsync());
        Assert.Equal(3, error.Flatten().InnerExceptions.Count); Assert.Equal(1, report.GetParameterValue("CleanCount")); Assert.False(report.IsPrepared);
    }

    /// <summary>未等待的方法任务不能被结束清理并发重入，也不生成成功快照。</summary>
    [Fact]
    public async Task PendingMethodTaskRejectsUnsafeFinishDispatch()
    {
        using Report report = await CreateAsync();
        TaskCompletionSource<int> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        report.SetParameterValue("Gate", gate.Task);
        report.Document.ScriptCode = "System.Threading.Tasks.Task<int> Later() => (System.Threading.Tasks.Task<int>)Parameters.Get(\"Gate\"); void Ended(object s, EventArgs e) { Report.SetParameterValue(\"Cleaned\", true); }";
        report.FinishReportEvent = "Ended"; report.AllowScriptExecution = true; int finishes = 0;
        report.StartReport += (_, _) => report.InvokeMethod("Later", []); report.FinishReport += (_, _) => finishes++;
        try { await Assert.ThrowsAnyAsync<Exception>(() => report.PrepareAsync()); }
        finally { gate.TrySetResult(1); }
        Assert.Equal(1, finishes); Assert.Null(report.GetParameterValue("Cleaned")); Assert.False(report.IsPrepared);
    }

    /// <summary>不支持的类语义不得静默删掉后运行，尤其不能忽略构造器或继承。</summary>
    /// <param name="code">带构造器、继承、类特性或额外类型的完整脚本声明。</param>
    /// <returns>验证准备阶段拒绝脚本、保留原文且未触发开始事件的异步任务。</returns>
    [Theory]
    [InlineData("namespace ArtsReport.Scripts { public class ReportScript { public ReportScript() {} } }")]
    [InlineData("namespace ArtsReport.Scripts { public class ReportScript : IDisposable { public void Dispose() {} } }")]
    [InlineData("namespace ArtsReport.Scripts { [Serializable] public class ReportScript { private int value; } }")]
    [InlineData("namespace ArtsReport.Scripts { public class ReportScript {} public class Extra {} }")]
    [InlineData("namespace FastReport { public class ReportScript { public ReportScript() {} } }")]
    [InlineData("namespace FastReport { public class ReportScript : IDisposable { public void Dispose() {} } }")]
    [InlineData("namespace FastReport { [Serializable] public class ReportScript { private int value; } }")]
    [InlineData("namespace FastReport { public class ReportScript {} public class Extra {} }")]
    public async Task UnsupportedNativeClassSemanticsAreNotSilentlyDiscarded(string code)
    {
        using Report report = await CreateAsync(); report.Document.ScriptCode = code; report.AllowScriptExecution = true;
        int starts = 0; report.StartReport += (_, _) => starts++;
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync());
        Assert.Equal(code, report.Document.ScriptCode); Assert.Equal(0, starts); Assert.False(report.IsPrepared);
    }

    /// <summary>普通属性/静态同步方法与已注册业务类型可编译；原生声明不要求改写模板正文。</summary>
    [Fact]
    public async Task NativePropertiesAndStaticHandlersWork()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "namespace FastReport { public class ReportScript { private int Value { get; set; } = 7; private static void Started(object s, System.EventArgs e) {} int Read() => Value; } }";
        report.StartReportEvent = "Started"; report.AllowScriptExecution = true;
        report.StartReport += (_, _) => Assert.Equal(7, report.InvokeMethod("Read", []));
        await report.PrepareAsync(); Assert.True(report.IsPrepared);
    }

    /// <summary>当前设计器编辑/撤销/重做不丢命名事件元数据；不等同旧WASM已升级。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task DesignerHistoryPreservesNamedEvents(string extension)
    {
        using Report report = await CreateAsync(); report.StartReportEvent = "Started"; report.FinishReportEvent = "Ended";
        var state = new ArtsReport.Designer.WebAssembly.State.DesignerState();
        string file = "events." + extension;
        await state.OpenTemplateAsync(await report.SaveContentAsync(file), file); Assert.Null(state.ErrorMessage);
        state.UpdateReportScriptCode(NativeScript); await state.UndoAsync(); await state.RedoAsync();
        using Report reopened = await Report.FromStringAsync(await state.SaveTemplateAsync(file), file);
        Assert.Equal("Started", reopened.StartReportEvent); Assert.Equal("Ended", reopened.FinishReportEvent);
    }

    /// <summary>无效事件标识符在初始化前拒绝，不能先运行带副作用的代码再发现配置错误。</summary>
    [Fact]
    public async Task InvalidNameRejectedBeforeInitialization()
    {
        using Report report = await CreateAsync(); report.StartReportEvent = "Started();";
        report.Document.ScriptCode = "Report.SetParameterValue(\"Executed\", true);"; report.AllowScriptExecution = true;
        await Assert.ThrowsAsync<ArgumentException>(() => report.PrepareAsync()); Assert.Null(report.GetParameterValue("Executed"));
    }

    /// <summary>错误事件签名先于普通初始化副作用被拒绝，不只是方法体本身未分派。</summary>
    [Fact]
    public async Task SignatureValidationPrecedesUserInitialization()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "Report.SetParameterValue(\"Initialized\", true); int Bad(object s, EventArgs e) => 1;";
        report.StartReportEvent = "Bad"; report.AllowScriptExecution = true;
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync()); Assert.Null(report.GetParameterValue("Initialized"));
    }

    private static Task<Report> CreateAsync() => Report.FromStringAsync(Template, "events.json");
}

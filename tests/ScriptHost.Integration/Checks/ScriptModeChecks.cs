using System.Diagnostics;
using System.Runtime.CompilerServices;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ScriptHost.Integration.Checks;

/// <summary>借助真实渲染结果、实例字段和进程号核对编译选装、事务隔离与失效回收，无需访问打印设备。</summary>
internal static class ScriptModeChecks
{
    private const string Template = """
        {"dataSources":[{"name":"Rows","kind":"Object","enabled":true,"fields":[{"name":"Name","dataType":"String"}]}],
         "pages":[{"bands":[{"kind":"Data","height":7,"dataSourceName":"Rows","components":[
         {"$type":"text","name":"Item","width":150,"height":7,"expression":"[Fields.Name]"}]}]}]}
        """;

    private const string Script = """
        Parameters.Set("HostPid", System.Environment.ProcessId);
        int calls = 0;
        string Label() => (++calls).ToString() + ":" + Context.GetCurrentFieldValue("Name");
        int Next() => ++calls;
        void Fail() => throw new System.InvalidOperationException("ExpectedFailure");
        void Stall() => System.Threading.Thread.Sleep(10000);
        """;

    /// <summary>基础表达式可用，显式脚本和模板授权必须失败，发布目录不能带 Roslyn 或独立宿主。</summary>
    internal static async Task VerifyStaticAsync()
    {
        using var report = await Report.FromStringAsync(Template);
        report.RegisterJsonData("Rows", """[{"Name":"Plain"}]""");
        VerifyLabel(await report.PrepareAsync(), "Plain");
        try
        {
            report.AllowScriptExecution = true;
            throw new InvalidOperationException("无脚本版本接受了模板授权。");
        }
        catch (PlatformNotSupportedException) when (!report.AllowScriptExecution) { }
        try
        {
            await report.ExecuteScriptAsync("return 1;");
            throw new InvalidOperationException("无脚本版本执行了 C#。");
        }
        catch (PlatformNotSupportedException) { }
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "ScriptHost")) ||
            Directory.EnumerateFiles(AppContext.BaseDirectory, "Microsoft.CodeAnalysis*.dll", SearchOption.AllDirectories).Any())
            throw new InvalidOperationException("无脚本部署混入了编译器或宿主。");
    }

    /// <summary>验证复用范围和独占状态，即使上一张单据保留了脚本实例，也不能把字段或表传递给下一张。</summary>
    internal static async Task VerifyScriptsAsync()
    {
        int first = await PrepareAsync("A", "First");
        int second = await PrepareAsync("A", "Second");
        if (first != second) throw new InvalidOperationException("相同信任范围的健康进程未被复用。");
        if (RuntimeFeature.IsDynamicCodeSupported) return;
        int other = await PrepareAsync("B", "Other");
        if (other == second) throw new InvalidOperationException("不同信任范围共用了脚本进程。");
        if (await PrepareAsync(null, "Default1") == await PrepareAsync(null, "Default2"))
            throw new InvalidOperationException("未显式指定复用标识的报表共享了宿主。");
        int failed = await PrepareAsync("A", "Error", "Fail");
        if (failed == await PrepareAsync("A", "Recovered"))
            throw new InvalidOperationException("失败的脚本进程重新入池。");
        int stalled = await PrepareAsync("A", "Timeout", "Stall");
        if (stalled == await PrepareAsync("A", "Resumed"))
            throw new InvalidOperationException("超时进程没有退役。");
    }

    /// <summary>每轮创建独立报表并校验业务行、脚本字段与准备后的方法。失败用例只能在指定脚本操作处失败。</summary>
    /// <param name="key">信任范围，空值测试默认的一次性进程。</param>
    /// <param name="row">用作当前请求唯一标识的合成行值。</param>
    /// <param name="fault">可选的故障注入方法名。</param>
    /// <returns>远端实际执行脚本的进程号，或 JIT 业务进程号。</returns>
    private static async Task<int> PrepareAsync(string? key, string row, string? fault = null)
    {
        using var report = await Report.FromStringAsync(Template.Replace("[Fields.Name]", "Label()"));
        report.ScriptHostReuseKey = key;
        report.Document.ScriptCode = Script;
        report.RegisterJsonData("Rows", $$"""[{"Name":"{{row}}"}]""");
        report.AllowScriptExecution = true;
        var timer = Stopwatch.StartNew();
        var layout = await report.PrepareAsync();
        timer.Stop();
        VerifyLabel(layout, "1:" + row);
        if (report.GetParameterValue("HostPid") is not int pid || (pid == Environment.ProcessId) != RuntimeFeature.IsDynamicCodeSupported)
            throw new InvalidOperationException("脚本进程归属错误。");
        if (report.InvokeMethod("Next", []) is not 2)
            throw new InvalidOperationException("会话字段未保留或与上一张单据交叉。");
        Console.WriteLine($"row={row}, pid={pid}, prepare={timer.Elapsed.TotalMilliseconds:F1}ms");
        if (fault is null) return pid;
        report.ScriptWaitTimeout = TimeSpan.FromSeconds(1);
        try
        {
            report.InvokeMethod(fault, []);
            throw new InvalidOperationException("预设脚本故障未触发。");
        }
        catch (ReportScriptException error) when (fault == "Fail" || error.InnerException is TimeoutException) { }
        return pid;
    }

    /// <summary>直接核对唯一布局组件，不允许把错误文本、旧业务值或模板表达式当作输出。</summary>
    /// <param name="layout">当前准备的真实分页布局。</param>
    /// <param name="expected">预期的完整值。</param>
    private static void VerifyLabel(ReportLayoutDocument layout, string expected)
    {
        var content = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Single(component => component.SourceName == "Item").Content;
        if (content is not TextLayoutContent label || label.Text != expected)
            throw new InvalidOperationException($"报表未显示预期值 {expected}。");
    }
}

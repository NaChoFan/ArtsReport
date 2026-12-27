using System.Runtime.CompilerServices;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace PackageConsumer.Checks;

/// <summary>只经由集成方可见的 Report API 检查动态脚本、宿主边界和出错恢复。</summary>
internal static class DynamicScriptChecks
{
    private const string Template = """
        {
          "dataSources":[{"name":"Rows","kind":"Object","fields":[{"name":"Name","dataType":"String"}]}],
          "pages":[{"bands":[{"kind":"Data","height":150,"dataSourceName":"Rows","components":[
            {"$type":"text","name":"Item","width":150,"height":10,"expression":"Label()"}
          ]}]}]
        }
        """;

    /// <summary>先验证未授权的模板不会执行，再分别检查缺宿主、普通进程或独立进程中的可信脚本。</summary>
    /// <param name="missingHost">本次是否由验收脚本临时移走独立宿主。</param>
    internal static async Task VerifyAsync(bool missingHost)
    {
        using Report report = await Report.FromStringAsync(Template);
        report.Document.ScriptCode = """
            Report.SetParameterValue("Initialized", true);
            void Started(object sender, EventArgs args) { }
            """;
        report.StartReportEvent = "Started";
        try
        {
            await report.PrepareAsync();
            throw new InvalidOperationException("未授权的命名脚本事件被接受。");
        }
        catch (ReportScriptException) when (!report.IsPrepared && report.GetParameterValue("Initialized") is null) { }

        if (missingHost)
        {
            try
            {
                await report.ExecuteScriptAsync("return 42;");
                throw new InvalidOperationException("缺少 ScriptHost 时不应执行动态脚本。");
            }
            catch (PlatformNotSupportedException error) when (error.Message.Contains("ScriptHost")) { }
            Console.WriteLine("未部署 ScriptHost 时静态报表和脚本诊断通过。");
            return;
        }

        report.SetParameter("Price", 12.3456m);
        const string script = """
            Parameters.Set("Process", System.Environment.ProcessId);
            decimal amount = (decimal)Report.GetParameterValue("Price") * 3m;
            Report.SetParameterValue("Amount", amount);
            return amount;
            """;
        if (await report.ExecuteScriptAsync(script) is not 37.0368m ||
            report.GetParameterValue("Amount") is not 37.0368m ||
            report.GetParameterValue("Process") is not int processId ||
            (processId == Environment.ProcessId) != RuntimeFeature.IsDynamicCodeSupported)
            throw new InvalidOperationException("动态脚本进程、Decimal 参数或回写结果错误。");
        if (await report.ExecuteScriptAsync(script.Replace("3m", "4m")) is not 49.3824m ||
            report.GetParameterValue("Amount") is not 49.3824m || report.AllowScriptExecution)
            throw new InvalidOperationException("修改后的脚本没有生效或显式执行意外授权了模板。");
        Console.WriteLine($"业务进程 {Environment.ProcessId}，C# 脚本执行进程 {processId}。");

        await VerifyTemplateAsync(report);
        await VerifyReloadAndAbortAsync();
        await VerifyInterruptionAsync(report);
    }

    /// <summary>检查已发布应用内脚本主动取消、编译失败及更换脚本后重新准备，保留宿主订阅。</summary>
    private static async Task VerifyReloadAndAbortAsync()
    {
        using Report report = await Report.FromStringAsync(Template);
        report.RegisterJsonData("Rows", """[{"Name":"Pencil"}]""");
        report.AllowScriptExecution = true;
        report.StartReportEvent = "Begin";
        report.Document.ScriptCode = "void Begin(object sender, EventArgs e) { Report.Abort(); }";
        int finishes = 0;
        report.FinishReport += (_, _) => finishes++;
        try
        {
            await report.PrepareAsync();
            throw new InvalidOperationException("脚本主动中止仍然发布了布局。");
        }
        catch (OperationCanceledException) when (report.Aborted && !report.IsPrepared && finishes == 1) { }

        report.Document.ScriptCode = "void Begin(object sender, EventArgs e) { broken syntax }";
        try
        {
            await report.PrepareAsync();
            throw new InvalidOperationException("非法 C# 代码未报告错误。");
        }
        catch (ReportScriptException error) when (error.Message.Contains("CS") && !report.IsPrepared && finishes == 1) { }

        report.AddReferencedAssembly("System.Console.dll");
        report.Document.ScriptCode = """
            void Begin(object sender, EventArgs e)
            {
                System.Console.WriteLine("Console output");
                Report.NeedRefresh = true;
            }
            string Label() => "Changed-" + Context.GetCurrentFieldValue("Name");
            """;
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        if (!html.Contains("Changed-Pencil") || !report.NeedRefresh || report.Aborted || finishes != 2)
            throw new InvalidOperationException("脚本重新编译、运行状态或宿主事件订阅错误。");
        report.OnStartReport(EventArgs.Empty);
        if (await report.CalcAsync("await System.Threading.Tasks.Task.FromResult(42)") is not 42)
            throw new InvalidOperationException("已准备的脚本会话不能异步求值。");
        report.OnFinishReport(EventArgs.Empty);
        Console.WriteLine("动态脚本修改、事件、重新准备和取消恢复通过。");
    }

    /// <summary>按行读取数据，跨两页检查命名事件、保留的实例和预处理导出结果。</summary>
    private static async Task VerifyTemplateAsync(Report report)
    {
        report.Document.ScriptCode = """
            int calls = 0;
            void Started(object sender, EventArgs args)
            {
                calls++;
                Report.SetParameterValue("Prefix", Report.GetParameterValue("Input") + "-");
            }
            string Label() => (string)Report.GetParameterValue("Prefix") + Report.GetColumnValue("Rows.Name");
            void Ended(object sender, EventArgs args)
            {
                if (!Report.IsRunning) Report.SetParameterValue("Finished", ++calls);
            }
            int Next(int step) => calls += step;
            """;
        report.FinishReportEvent = "Ended";
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) =>
        {
            report.SetParameterValue("Input", "Sale");
            if (report.Calc("1 + 2") is not 3) throw new InvalidOperationException("开始事件中的 Calc 失败。");
        };
        report.RegisterJsonData("Rows", """[{"Name":"Pen"},{"Name":"Book"}]""");
        var prepared = await report.PrepareAsync();
        string[] labels = prepared.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(item => item.SourceName == "Item").Select(item => item.Content).OfType<TextLayoutContent>()
            .Select(item => item.Text).ToArray();
        if (prepared.Pages.Count != 2 || !labels.SequenceEqual(["Sale-Pen", "Sale-Book"]) ||
            report.GetParameterValue("Finished") is not 2 || report.InvokeMethod("Next", [3]) is not 5)
            throw new InvalidOperationException($"脚本事件、行上下文、分页或保留会话异常，实际标签为 {string.Join(", ", labels)}。");
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        byte[] pdf = (await report.RenderPreparedAsync(RenderFormat.Pdf)).Content;
        if (labels.Any(label => !html.Contains(label)) || !pdf.AsSpan().StartsWith("%PDF-"u8))
            throw new InvalidDataException("动态报表的 HTML 明细或 PDF 文件头错误。");
        report.AllowScriptExecution = false;
        if (report.InvokeMethod("Next", [1]) is not null)
            throw new InvalidOperationException("撤销授权后旧脚本会话仍然可用。");
    }

    /// <summary>验证调用方取消和独立宿主同步阻塞超时。普通进程只运行可取消的异步等待。</summary>
    private static async Task VerifyInterruptionAsync(Report report)
    {
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(250));
        try
        {
            await report.ExecuteScriptAsync("await System.Threading.Tasks.Task.Delay(10000); return 0;", cancel.Token);
            throw new InvalidOperationException("脚本未响应取消。");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            report.ScriptWaitTimeout = TimeSpan.FromSeconds(3);
            try
            {
                await report.ExecuteScriptAsync("System.Threading.Thread.Sleep(20000); return 0;");
                throw new InvalidOperationException("独立脚本宿主未中止同步阻塞。");
            }
            catch (ReportScriptException error) when (error.InnerException is TimeoutException || error.Message.Contains("超时")) { }
            report.ScriptWaitTimeout = TimeSpan.FromSeconds(30);
        }
        if (await report.ExecuteScriptAsync("return 6 * 7;") is not 42)
            throw new InvalidOperationException("脚本中断后无法恢复。");
    }
}

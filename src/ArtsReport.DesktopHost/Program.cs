using ArtsReport.DesktopHost.Protocol;
using System.IO;
using System.Text;
using System.Windows;
using ProductReport = ArtsReport.Wpf.Report;

namespace ArtsReport.DesktopHost;

/// <summary>C++等原生调用者使用的正式产品窗口入口，调用者不需要创建.NET窗体或本地业务服务。</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1 || args[0] is not ("--show-stdin" or "--design-stdin" or "--verify-stdin"))
                throw new InvalidDataException("请选择受支持的产品窗口入口。");
            using BufferedStream input = new(Console.OpenStandardInput());
            using var request = HostProtocol.Parse(HostProtocol.ReadFrame(input) ?? throw new InvalidDataException("缺少窗口请求。"));
            if (args[0] == "--verify-stdin") return VerifyAsync(request.RootElement).GetAwaiter().GetResult();

            using CancellationTokenSource cancellation = new();
            // 控制管道只负责合作取消；EOF不是保存或成功的依据。后台读取不持有报表对象。
            WindowControl control=new(cancellation);
            _ = Task.Run(() => control.Read(input));
            System.Windows.Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            int result = 1;
            app.Startup += async (_, _) =>
            {
                ProductReport report = new();
                string state="completed";string? failure=null;
                try
                {
                    await HostProtocol.LoadAsync(report, request.RootElement, args[0] == "--design-stdin", cancellation.Token);
                    report.WindowOpened += () => HostProtocol.Write(new { version = 1, state = "ready" });
                    if (args[0] == "--design-stdin") await report.DesignAsync(cancellation.Token);
                    else await report.ShowAsync(cancellation.Token);
                }
                catch (OperationCanceledException) when(cancellation.IsCancellationRequested) { state="canceled"; }
                catch (Exception error) { state="failed";failure=error.Message; }
                try
                {
                    var outcome=await WindowOutcome.CaptureAsync(report,state,failure??control.Failure);
                    try { report.Dispose(); } catch(Exception error) { outcome.Fail("窗口清理失败："+error.Message); }
                    result=outcome.Write(HostProtocol.Write);
                }
                catch(IOException) { result=1; }
                finally { app.Shutdown(result); }
            };
            return app.Run();
        }
        catch (Exception error) { Fail(error); return 1; }
    }

    private static async Task<int> VerifyAsync(System.Text.Json.JsonElement request)
    {
        using ProductReport report = new();
        await HostProtocol.LoadAsync(report, request, false, default);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(ArtsReport.Rendering.RenderFormat.Html)).Content);
        using MemoryStream pdf = new(); await report.ExportAsync(ArtsReport.Rendering.RenderFormat.Pdf,pdf);
        var layout = await report.PrepareAsync();
        byte[] png = await report.RenderPageAsync(layout, 0);
        HostProtocol.Write(new { version = 1, state = "completed", saved = false, html, pdfBytes = pdf.Length, pngBytes = png.Length, pages = layout.Pages.Count });
        return 0;
    }

    private static void Fail(Exception error)
    {
        try { WindowOutcome outcome=new();outcome.Fail("产品窗口调用失败："+error.Message);outcome.Write(HostProtocol.Write); }
        catch (IOException) { }
    }
}

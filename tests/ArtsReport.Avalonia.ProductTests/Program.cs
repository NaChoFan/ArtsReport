using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using ArtsReport.Avalonia.ProductTests.Designer;
using AvaloniaApplication = Avalonia.Application;

namespace ArtsReport.Avalonia.ProductTests;

/// <summary>分别运行离屏控件检查或包含原生浏览器的完整设计会话。</summary>
internal static class Program
{
    /// <summary>在 UI 线程启动验收，Windows 原生 WebView2 要求单线程单元。</summary>
    /// <param name="args">无参使用离屏平台，传入 --webview 时使用操作系统的真实窗口。</param>
    /// <exception cref="TimeoutException">窗口未在规定时间内关闭。</exception>
    [STAThread]
    private static void Main(string[] args)
    {
        Console.WriteLine(RuntimeFeature.IsDynamicCodeSupported ? "运行模式：JIT" : "运行模式：Native AOT");
#if EXPECT_NATIVE_AOT
        if (RuntimeFeature.IsDynamicCodeSupported) throw new InvalidOperationException("此用例应运行 Native AOT 发布产物。");
#else
        if (!RuntimeFeature.IsDynamicCodeSupported) throw new InvalidOperationException("此用例应由普通 .NET 运行时执行。");
#endif

        bool webView = args switch
        {
            [] => false,
            ["--webview"] => true,
            _ => throw new ArgumentException("支持的选项为 --webview。")
        };
        var builder = AppBuilder.Configure<AvaloniaApplication>();
        if (webView) builder.UsePlatformDetect().SetupWithClassicDesktopLifetime([]);
        else builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true }).SetupWithoutStarting();

        var owner = new Window { ShowInTaskbar = false, ShowActivated = false };
        if (webView)
        {
            var app = AvaloniaApplication.Current!;
            app.Styles.Add(new FluentTheme());
            ((IClassicDesktopStyleApplicationLifetime)app.ApplicationLifetime!).MainWindow = owner;
            if (OperatingSystem.IsWindows()) owner.Position = new PixelPoint(-8000, -8000);
        }
        owner.Show();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(webView ? 180 : 30));
        Task check = webView ? WebViewChecks.RunAsync(owner, timeout) : DesignerChecks.RunAsync(owner, timeout);
        Dispatcher.UIThread.MainLoop(timeout.Token);
        if (!check.IsCompleted) throw new TimeoutException("设计器未在限定时间内关闭。");
        // 同步入口确保 STAThread 应用于真正的进程入口。此时任务已完成，只传播验收异常。
        check.GetAwaiter().GetResult();
        owner.Close();
        Console.WriteLine(webView ? "原生 WebView 打开、保存、关窗和重读 FRX 通过。" : "Avalonia 设计器绑定、静态资源、消息编码与取消关闭通过。");
    }
}

using Avalonia;
using ArtsReport.Desktop.Hosting;

namespace ArtsReport.Desktop;

/// <summary>
/// 提供桌面应用程序入口。
/// </summary>
public static class Program
{
    /// <summary>
    /// 启动 Avalonia 桌面应用程序。
    /// </summary>
    /// <param name="args">命令行参数。</param>
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            DesignerDesktopRuntime.Host = LocalDesignerHost.StartAsync().GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            DesignerDesktopRuntime.SetStartupError(exception);
        }

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            // Avalonia 的 UI 消息循环退出后再停止本地 HTTP 宿主，避免在 Exit 事件的 UI
            // 线程里同步等待 StopAsync 形成死锁，导致窗口已关而进程仍然驻留。
            DesignerDesktopRuntime.StopHostAsync().GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// 创建 Avalonia 应用构建器。
    /// </summary>
    /// <returns>Avalonia 应用构建器。</returns>
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
    }
}

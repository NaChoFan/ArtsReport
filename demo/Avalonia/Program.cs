using Demo.Avalonia.Verification;
using Avalonia;
namespace Demo.Avalonia;
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 验证分支不建立 UI 上下文，独立检查本程序的图形和脚本运行依赖。
        if (args is ["--verify"]) { Environment.ExitCode = DemoVerification.RunAsync().GetAwaiter().GetResult(); return; }
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}

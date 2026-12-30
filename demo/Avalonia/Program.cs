using Avalonia;

namespace Demo.Avalonia;

/// <summary>启动 Avalonia 桌面报表示例。</summary>
internal static class Program
{
    /// <summary>按当前操作系统初始化桌面窗口。</summary>
    /// <param name="args">传给 Avalonia 的启动参数。</param>
    [STAThread]
    private static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

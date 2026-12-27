using Demo.Wpf.Verification;
using Demo.Wpf.Views;
using System.Windows;
using System.IO;
using Report = ArtsReport.Wpf.Report;
namespace Demo.Wpf;
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 此分支在建立 UI 上下文前验证依赖，不阻塞窗口线程。
        if (args is ["--verify"]) { Environment.ExitCode = DemoVerification.RunAsync().GetAwaiter().GetResult(); return; }
        Application app = new();
        app.Run(new MainWindow());
    }
}

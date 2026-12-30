using Demo.WinForms.Views;

namespace Demo.WinForms;

/// <summary>启动 WinForms 报表示例。</summary>
internal static class Program
{
    /// <summary>在主线程运行窗体，关闭窗体时退出。</summary>
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new DemoForm());
    }
}

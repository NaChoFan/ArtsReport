using System.Windows;
using Demo.Wpf.Views;

namespace Demo.Wpf;

/// <summary>在 WPF 界面线程启动报表示例。</summary>
internal static class Program
{
    /// <summary>显示主窗口，关闭时结束应用。</summary>
    [STAThread]
    private static void Main() => new Application().Run(new MainWindow());
}

using System.Windows;
using Demo.Wpf.Services;
using Demo.Wpf.ViewModels;

namespace Demo.Wpf.Views;

/// <summary>
/// WPF 交互式 API 演示台主窗口，仅负责挂载 ViewModel 与管理窗口生命周期取消令牌。
/// </summary>
public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _closing = new();

    /// <summary>
    /// 初始化 XAML 布局并绑定 <see cref="MainWindowViewModel"/>。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        var shell = new WpfShellService(this);
        DataContext = new MainWindowViewModel(shell, () => _closing.Token);
    }

    /// <summary>
    /// 窗口关闭时取消尚在执行的异步报表调用。
    /// </summary>
    /// <param name="e">窗口关闭事件参数。</param>
    protected override void OnClosed(EventArgs e)
    {
        _closing.Cancel();
        base.OnClosed(e);
    }
}

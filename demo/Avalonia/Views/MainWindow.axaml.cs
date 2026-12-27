using Avalonia.Controls;
using Demo.Avalonia.Services;
using Demo.Avalonia.ViewModels;

namespace Demo.Avalonia.Views;

/// <summary>
/// Avalonia 交互式 API 演示台主窗口，仅负责初始化界面并绑定 <see cref="MainWindowViewModel"/>。
/// </summary>
internal partial class MainWindow : Window
{
    private readonly CancellationTokenSource _closing = new();

    /// <summary>
    /// 加载 AXAML 声明式布局并注入视图模型。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        var shell = new AvaloniaShellService(this);
        DataContext = new MainWindowViewModel(shell, () => _closing.Token);
    }

    /// <summary>
    /// 窗口关闭时取消尚在运行的报表异步调用。
    /// </summary>
    /// <param name="e">窗口关闭事件参数。</param>
    protected override void OnClosed(EventArgs e)
    {
        _closing.Cancel();
        base.OnClosed(e);
    }
}

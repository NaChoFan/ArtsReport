using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArtsReport.Avalonia.Views;

namespace ArtsReport.Avalonia.Preview;

/// <summary>显示本次预览可用的打印机与份数，仅返回用户选择，不执行设备操作。</summary>
internal partial class PrinterSelectionWindow : Window
{
    /// <summary>加载声明式选机界面，设计时不读取系统队列。</summary>
    public PrinterSelectionWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Icon ??= WindowIconProvider.DefaultIcon;
    }

    /// <summary>明确确认当前选机草稿。</summary>
    /// <param name="sender">打印确认按钮。</param>
    /// <param name="e">本次交互事件。</param>
    private void Confirm(object? sender, RoutedEventArgs e) => Close(true);

    /// <summary>取消后丢弃本次选择。</summary>
    /// <param name="sender">取消按钮。</param>
    /// <param name="e">本次交互事件。</param>
    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);
}

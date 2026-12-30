using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArtsReport.Avalonia.Views;

namespace ArtsReport.Avalonia.Preview;

/// <summary>仅向预览窗口返回用户的确认结果，不访问报表或打印设备。</summary>
internal partial class PrintConfirmation : Window
{
    /// <summary>加载确认窗口的声明式布局，确认文字由调用窗口提供。</summary>
    public PrintConfirmation()
    {
        AvaloniaXamlLoader.Load(this);
        Icon ??= WindowIconProvider.DefaultIcon;
    }

    /// <summary>用户明确确认打印当前预览范围后返回同意。</summary>
    /// <param name="sender">确认按钮。</param>
    /// <param name="e">本次按钮点击。</param>
    private void Confirm(object? sender, RoutedEventArgs e) => Close(true);

    /// <summary>关闭确认窗口，保留现有报表预览。</summary>
    /// <param name="sender">取消按钮。</param>
    /// <param name="e">本次按钮点击。</param>
    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);
}

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace Demo.Avalonia.Views;

// 仅为示例的打印确认，不实现报表预览或设计窗口。
internal partial class PrintConfirmation : Window
{
    internal PrintConfirmation() => AvaloniaXamlLoader.Load(this);
    private void Confirm(object? sender, RoutedEventArgs args) => Close(true);
    private void Cancel(object? sender, RoutedEventArgs args) => Close(false);
}

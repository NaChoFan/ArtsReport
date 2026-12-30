using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Demo.Avalonia.Views;

/// <summary>只返回用户确认的打印机名称，关闭或取消时返回空。</summary>
internal partial class PrintConfirmation : Window
{
    /// <summary>显示主窗口查询到的打印机列表。</summary>
    /// <param name="printers">至少一台本机打印机的名称。</param>
    /// <param name="preferred">报表或系统默认队列，找不到时由用户手动选择。</param>
    internal PrintConfirmation(IEnumerable<string> printers, string? preferred)
    {
        InitializeComponent();
        string[] names = printers.ToArray();
        Printer.ItemsSource = names;
        Printer.SelectedItem = names.FirstOrDefault(name => string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>返回本次选中的打印机。</summary>
    private void Confirm_Click(object? sender, RoutedEventArgs e) => Close(Printer.SelectedItem);

    /// <summary>取消本次提交。</summary>
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}

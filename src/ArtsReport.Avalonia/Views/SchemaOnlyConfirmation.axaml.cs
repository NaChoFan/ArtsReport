using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace ArtsReport.Avalonia.Views;

/// <summary>确认本次设计窗口是否不携带预览记录。窗口只返回选择，不访问或更改业务数据。</summary>
internal partial class SchemaOnlyConfirmation : Window
{
    /// <summary>加载声明式窗口，提示文字由共享设计流程提供。</summary>
    public SchemaOnlyConfirmation()
    {
        AvaloniaXamlLoader.Load(this);
        Icon ??= WindowIconProvider.DefaultIcon;
    }

    /// <summary>明确同意后只为本次设计返回确认，不保存偏好。</summary>
    /// <param name="sender">继续设计按钮。</param>
    /// <param name="e">本次点击事件。</param>
    private void Confirm(object? sender, RoutedEventArgs e) => Close(true);

    /// <summary>取消打开，不将业务数据交给设计器。</summary>
    /// <param name="sender">取消按钮。</param>
    /// <param name="e">本次点击事件。</param>
    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);
}

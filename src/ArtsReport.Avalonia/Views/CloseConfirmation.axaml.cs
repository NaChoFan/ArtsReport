using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArtsReport.Desktop.Runtime.Designer;

namespace ArtsReport.Avalonia.Views;

/// <summary>在关闭设计器前询问如何处理尚未保存的修改，不直接操作报表或文件。</summary>
internal partial class CloseConfirmation : Window
{
    /// <summary>加载确认窗口，并沿用设计器的应用图标。</summary>
    public CloseConfirmation()
    {
        AvaloniaXamlLoader.Load(this);
        Icon ??= WindowIconProvider.DefaultIcon;
    }

    /// <summary>显示模态确认框。系统关闭窗口时没有按钮结果，须按取消处理，避免枚举零值触发保存。</summary>
    /// <param name="owner">拥有当前编辑会话的设计器窗口。</param>
    /// <returns>用户选择的操作，关闭确认框或按 Esc 时返回取消。</returns>
    internal static async Task<CloseChoice> AskAsync(Window owner) =>
        await new CloseConfirmation().ShowDialog<CloseChoice?>(owner) ?? CloseChoice.Cancel;

    /// <summary>请求宿主保存，保存成功后才允许关闭设计器。</summary>
    /// <param name="sender">保存按钮。</param>
    /// <param name="e">单击或默认按键触发的事件。</param>
    private void Save(object? sender, RoutedEventArgs e) => Close(CloseChoice.Save);

    /// <summary>明确放弃未保存的修改，保留已保存的模板。</summary>
    /// <param name="sender">不保存按钮。</param>
    /// <param name="e">按钮触发的事件。</param>
    private void Discard(object? sender, RoutedEventArgs e) => Close(CloseChoice.Discard);

    /// <summary>取消关闭请求，保留编辑会话。</summary>
    /// <param name="sender">取消按钮。</param>
    /// <param name="e">单击或 Esc 触发的事件。</param>
    private void Cancel(object? sender, RoutedEventArgs e) => Close(CloseChoice.Cancel);
}

using System.Windows.Input;

namespace ArtsReport.Wpf.Preview;

/// <summary>每个预览窗口独立的命令，执行前再次检查状态，阻止工作期间重入。</summary>
/// <param name="enabled">查询当前窗口是否允许该操作。</param>
/// <param name="action">仅在命令允许时执行的窗口操作。</param>
internal sealed class PreviewCommand(Func<bool> enabled, Action action) : ICommand
{
    /// <summary>操作开始、结束或更换预览时通知绑定按钮重新判断可用性。</summary>
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc/>
    public bool CanExecute(object? parameter) => enabled();

    /// <inheritdoc/>
    public void Execute(object? parameter)
    {
        if (enabled()) action();
    }

    /// <summary>在窗口调度线程通知绑定目标，不订阅全局命令事件。</summary>
    internal void Invalidate() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

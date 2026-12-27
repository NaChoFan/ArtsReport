using System.Windows.Input;

namespace Demo.Wpf.ViewModels;

/// <summary>
/// 标准同步 <see cref="ICommand"/> 实现，用于将按钮交互安全绑定到 ViewModel 方法。
/// </summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    /// <summary>
    /// 创建同步命令实例。
    /// </summary>
    /// <param name="execute">命令触发时执行的操作。</param>
    /// <param name="canExecute">可选可执行状态判断委托。</param>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter)
    {
        return _canExecute?.Invoke() ?? true;
    }

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _execute();
        }
    }

    /// <summary>
    /// 通知绑定控件重新评估命令的可用状态。
    /// </summary>
    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}

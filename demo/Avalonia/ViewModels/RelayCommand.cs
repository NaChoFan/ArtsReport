using System.Windows.Input;

namespace Demo.Avalonia.ViewModels;

/// <summary>
/// 标准同步 <see cref="ICommand"/> 实现，用于将 Avalonia 按钮命令绑定到 ViewModel 方法。
/// </summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    /// <summary>
    /// 创建同步命令实例。
    /// </summary>
    /// <param name="execute">触发时执行的操作。</param>
    /// <param name="canExecute">可选可执行条件判断。</param>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _execute();
        }
    }

    /// <summary>
    /// 通知视图重新评估命令是否可用。
    /// </summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

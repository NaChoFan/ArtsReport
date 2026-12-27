using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Demo.Wpf.ViewModels;

/// <summary>
/// 提供标准的 <see cref="INotifyPropertyChanged"/> 属性变更通知基类，供所有 WPF ViewModel 继承。
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 在新值与当前值不同时更新字段并触发属性变更通知。
    /// </summary>
    /// <typeparam name="T">属性类型。</typeparam>
    /// <param name="field">支持字段引用。</param>
    /// <param name="value">目标新值。</param>
    /// <param name="propertyName">自动捕获的属性名称。</param>
    /// <returns>若值发生变化返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// 显式通知视图指定属性已发生变更。
    /// </summary>
    /// <param name="propertyName">属性名称。</param>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

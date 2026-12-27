using Demo.Examples.Catalog;

namespace Demo.Avalonia.ViewModels;

/// <summary>
/// 表示 Avalonia 参数表中的单行可编辑参数项。
/// </summary>
public sealed class ParameterInputViewModel : ObservableObject
{
    private string _value;

    /// <summary>
    /// 根据参数规格构造单行参数视图模型。
    /// </summary>
    /// <param name="spec">参数元数据规格。</param>
    public ParameterInputViewModel(ExampleParameterSpec spec)
    {
        Spec = spec ?? throw new ArgumentNullException(nameof(spec));
        _value = spec.DefaultValue;
    }

    /// <summary>
    /// 获取原始参数元数据规格。
    /// </summary>
    public ExampleParameterSpec Spec { get; }

    /// <summary>
    /// 获取参数在 C# 方法签名中的名称。
    /// </summary>
    public string Name => Spec.Name;

    /// <summary>
    /// 获取参数中文标题。
    /// </summary>
    public string DisplayName => Spec.DisplayName;

    /// <summary>
    /// 获取参数 C# 类型文本。
    /// </summary>
    public string TypeName => Spec.TypeName;

    /// <summary>
    /// 获取必填/可选徽章文案。
    /// </summary>
    public string RequiredLabel => Spec.Required ? "必填" : "可选";

    /// <summary>
    /// 获取参数说明与取值范围提示。
    /// </summary>
    public string Description => Spec.Description;

    /// <summary>
    /// 获取是否为布尔开关参数。
    /// </summary>
    public bool IsBoolean => Spec.Kind == ExampleParameterKind.Boolean;

    /// <summary>
    /// 获取是否为下拉单选参数。
    /// </summary>
    public bool IsChoice => Spec.Kind == ExampleParameterKind.Choice;

    /// <summary>
    /// 获取是否为文本/数字输入参数。
    /// </summary>
    public bool IsTextInput => !IsBoolean && !IsChoice;

    /// <summary>
    /// 获取合法候选值列表。
    /// </summary>
    public IReadOnlyList<string> AllowedValues => Spec.AllowedValues;

    /// <summary>
    /// 获取该参数是否允许编辑。
    /// </summary>
    public bool IsEditable => Spec.IsEditable;

    /// <summary>
    /// 获取或设置字符串形式的参数当前值。
    /// </summary>
    public string Value
    {
        get => _value;
        set
        {
            if (SetProperty(ref _value, value))
            {
                OnPropertyChanged(nameof(BoolValue));
            }
        }
    }

    /// <summary>
    /// 获取或设置复选框绑定的布尔值。
    /// </summary>
    public bool BoolValue
    {
        get => bool.TryParse(_value, out bool parsed) && parsed;
        set => Value = value ? "true" : "false";
    }

    /// <summary>
    /// 恢复为规格默认值。
    /// </summary>
    public void Reset() => Value = Spec.DefaultValue;
}

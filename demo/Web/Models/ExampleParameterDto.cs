namespace Demo.Web.Models;

/// <summary>
/// 表示返回给浏览器的示例参数元数据，用于渲染参数说明表与在线编辑表单。
/// </summary>
public sealed class ExampleParameterDto
{
    /// <summary>
    /// 获取参数在 C# 方法中的真实名称。
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 获取参数的中文标题。
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// 获取参数的 C# 类型名称。
    /// </summary>
    public required string TypeName { get; init; }

    /// <summary>
    /// 获取参数控件类型标识（例如 <c>Text</c>、<c>Integer</c>、<c>Boolean</c>、<c>Choice</c>）。
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// 获取该参数是否为必填项。
    /// </summary>
    public bool Required { get; init; }

    /// <summary>
    /// 获取参数默认值字符串。
    /// </summary>
    public required string DefaultValue { get; init; }

    /// <summary>
    /// 获取参数用途与约束说明。
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// 获取候选项列表（仅在枚举/下拉类型时非空）。
    /// </summary>
    public IReadOnlyList<string> AllowedValues { get; init; } = [];

    /// <summary>
    /// 获取该参数是否允许在界面中修改。
    /// </summary>
    public bool IsEditable { get; init; }
}

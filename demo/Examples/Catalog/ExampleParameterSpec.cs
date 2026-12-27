namespace Demo.Examples.Catalog;

/// <summary>
/// 描述示例方法的单个输入参数，帮助开发人员直观理解“参数名、类型、是否必填、默认值及约束”，
/// 并驱动演示界面生成可在线试调的表单控件。
/// </summary>
public sealed class ExampleParameterSpec
{
    /// <summary>
    /// 获取参数在 C# 方法签名中的真实名称（例如 <c>caption</c>、<c>format</c>）。
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 获取面向开发人员的中文参数标题（例如“报表标题”、“导出格式”）。
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// 获取参数的 C# 类型名称文本（例如 <c>string</c>、<c>RenderFormat</c>、<c>decimal</c>）。
    /// </summary>
    public required string TypeName { get; init; }

    /// <summary>
    /// 获取该参数对应的交互输入类型。
    /// </summary>
    public ExampleParameterKind Kind { get; init; } = ExampleParameterKind.Text;

    /// <summary>
    /// 获取该参数是否为必填项。
    /// </summary>
    public bool Required { get; init; } = true;

    /// <summary>
    /// 获取参数的默认值文本（用于界面初始化及“恢复默认参数”操作）。
    /// </summary>
    public required string DefaultValue { get; init; }

    /// <summary>
    /// 获取参数的详细业务说明、格式要求与取值范围提示。
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// 获取当 <see cref="Kind"/> 为 <see cref="ExampleParameterKind.Choice"/> 时的全部合法候选项。
    /// </summary>
    public IReadOnlyList<string> AllowedValues { get; init; } = [];

    /// <summary>
    /// 获取该参数是否允许在演示界面中直接修改后运行。
    /// </summary>
    public bool IsEditable { get; init; } = true;
}

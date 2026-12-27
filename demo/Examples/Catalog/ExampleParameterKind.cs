namespace Demo.Examples.Catalog;

/// <summary>
/// 表示示例输入参数的交互控件类型，用于桌面端与 Web 端自动生成合适的参数编辑表单。
/// </summary>
public enum ExampleParameterKind
{
    /// <summary>
    /// 单行文本输入。
    /// </summary>
    Text = 0,

    /// <summary>
    /// 多行文本输入（适用于 JSON 数据或脚本代码）。
    /// </summary>
    MultilineText = 1,

    /// <summary>
    /// 整数输入。
    /// </summary>
    Integer = 2,

    /// <summary>
    /// 小数或金额输入。
    /// </summary>
    Decimal = 3,

    /// <summary>
    /// 布尔开关（是/否）。
    /// </summary>
    Boolean = 4,

    /// <summary>
    /// 预定义枚举或候选列表单选。
    /// </summary>
    Choice = 5
}

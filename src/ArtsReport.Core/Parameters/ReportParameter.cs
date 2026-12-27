namespace ArtsReport.Core;

/// <summary>
/// 表示报表参数定义，用于模板计算、过滤和脚本上下文。
/// </summary>
public sealed class ReportParameter
{
    /// <summary>
    /// 获取或设置参数名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置参数显示名称。
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置参数数据类型名称。
    /// </summary>
    public string DataType { get; set; } = "String";

    /// <summary>
    /// 获取或设置参数默认值。
    /// </summary>
    public string? DefaultValue { get; set; }

    /// <summary>获取或设置子参数定义；名称相对当前节点，运行访问使用父子完整路径，父节点自身仍可有值。</summary>
    public List<ReportParameter> Parameters { get; set; } = [];
}

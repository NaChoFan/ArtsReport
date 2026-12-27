namespace ArtsReport.Core;

/// <summary>
/// 表示运行时报表参数值。
/// </summary>
public sealed class ReportParameterValue
{
    /// <summary>
    /// 初始化 <see cref="ReportParameterValue"/> 类的新实例。
    /// </summary>
    public ReportParameterValue()
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportParameterValue"/> 类的新实例。
    /// </summary>
    /// <param name="name">参数名称。</param>
    /// <param name="value">参数值。</param>
    public ReportParameterValue(string name, object? value)
    {
        Name = name;
        Value = value;
    }

    /// <summary>
    /// 获取或设置参数名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置参数值。
    /// </summary>
    public object? Value { get; set; }
}

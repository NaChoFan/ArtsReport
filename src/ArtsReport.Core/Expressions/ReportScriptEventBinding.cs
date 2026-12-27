namespace ArtsReport.Core;

/// <summary>
/// 表示报表对象上的一个脚本事件绑定，保存事件名称和对应 C# 脚本代码。
/// </summary>
public sealed class ReportScriptEventBinding
{
    /// <summary>
    /// 获取或设置脚本事件名称，例如 BeforePrint、AfterPrint 或 Click。
    /// </summary>
    public string EventName { get; set; } = "BeforePrint";

    /// <summary>
    /// 获取或设置事件触发时执行的 C# 脚本代码。
    /// </summary>
    public string Code { get; set; } = string.Empty;
}

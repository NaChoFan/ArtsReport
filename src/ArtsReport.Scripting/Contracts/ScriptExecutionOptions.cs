using System.Reflection;
using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>
/// 表示 C# 脚本执行选项。
/// </summary>
public sealed class ScriptExecutionOptions
{
    /// <summary>
    /// 获取或设置报表运行上下文。
    /// </summary>
    public ReportExecutionContext ExecutionContext { get; set; } = new();

    /// <summary>
    /// 获取或设置是否允许执行脚本。
    /// </summary>
    public bool AllowScriptExecution { get; set; }

    /// <summary>可信代码显式访问的宿主，为空时仅提供Context/Parameters/Row全局变量。</summary>
    public IReportScriptHost? ReportHost { get; set; }

    /// <summary>初始化前必须通过同步void(object,EventArgs)签名检查的命名事件，空列表不增加事件约束。</summary>
    public List<string> RequiredEventHandlers { get; } = [];

    /// <summary>
    /// 获取或设置脚本执行超时时间。
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 获取脚本允许引用的程序集集合。
    /// </summary>
    public List<Assembly> References { get; } = [];

    /// <summary>
    /// 获取脚本允许导入的命名空间集合。
    /// </summary>
    public List<string> Imports { get; } = ["System", "System.Linq", "ArtsReport.Core"];
}

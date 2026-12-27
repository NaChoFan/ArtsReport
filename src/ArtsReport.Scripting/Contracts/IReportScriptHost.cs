using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>脚本可访问的报表宿主边界；脚本层不反向引用Integration或桌面框架。</summary>
public interface IReportScriptHost
{
    /// <summary>当前报表模型，供可信脚本显式访问对象，不提供安全隔离。</summary>
    ReportDocument Document { get; }
    /// <summary>当前是否处于报表运行阶段。</summary>
    bool IsRunning { get; }
    /// <summary>当前准备是否已请求中止，供结束处理函数区分取消与普通错误。</summary>
    bool Aborted { get; }
    /// <summary>显式请求宿主稍后刷新；不在活动脚本内重入引擎。旧自定义宿主未实现时明确拒绝，不伪造已接受请求。</summary>
    bool NeedRefresh
    {
        get => throw new NotSupportedException("当前自定义脚本宿主未提供刷新请求状态。");
        set => throw new NotSupportedException("当前自定义脚本宿主未提供刷新请求状态。");
    }
    /// <summary>读取宿主参数，缺失返回null。</summary>
    object? GetParameterValue(string name);
    /// <summary>从同一参数体系读取变量，缺失返回null。</summary>
    object? GetVariableValue(string name);
    /// <summary>按数据源.字段读取活动行，已声明null转默认值；旧自定义宿主未提供该能力时明确拒绝，不静默返回假数据。</summary>
    object? GetColumnValue(string complexName) => throw new NotSupportedException("当前自定义脚本宿主未提供数据列读取能力。");
    /// <summary>按数据源.字段读取活动行并保留null；不为旧自定义宿主伪造字段内容。</summary>
    object? GetColumnValueNullable(string complexName) => throw new NotSupportedException("当前自定义脚本宿主未提供可空数据列读取能力。");
    /// <summary>设置运行参数，不改模板默认值。</summary>
    void SetParameterValue(string name, object? value);
    /// <summary>按名称取得原报表对象，缺失返回null。</summary>
    object? FindObject(string name);
    /// <summary>在活动脚本中计算表达式，未运行时返回null。</summary>
    object? Calc(string expression);
    /// <summary>调用本次脚本实例的方法，传递真实CLR参数；无活动脚本时返回null。</summary>
    object? InvokeMethod(string name, object?[]? arguments);
    /// <summary>显式分派开始生命周期；旧自定义宿主未提供时拒绝，标准宿主禁止在活动准备/事件内重入。</summary>
    void OnStartReport(EventArgs e) => throw new NotSupportedException("当前自定义脚本宿主未提供公开开始事件分派。");
    /// <summary>显式分派结束生命周期，不编译模板；不是Abort或异步任务等待入口。</summary>
    void OnFinishReport(EventArgs e) => throw new NotSupportedException("当前自定义脚本宿主未提供公开结束事件分派。");
    /// <summary>请求协作中止当前准备，不强杀线程或撤销打印。</summary>
    void Abort();
}

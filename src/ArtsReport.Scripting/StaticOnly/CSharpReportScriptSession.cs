using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>保留完整版本的脚本会话契约。基础版没有创建会话的入口。</summary>
public sealed class CSharpReportScriptSession : IDisposable
{
    /// <summary>基础版不允许直接创建脚本会话。</summary>
    private CSharpReportScriptSession() { }

    /// <summary>统一拒绝基础版不具备的脚本操作。</summary>
    private static PlatformNotSupportedException Unavailable() => new(CSharpReportScriptEngine.DynamicScriptUnavailable);

    /// <summary>基础版不分配脚本实例。</summary>
    public bool IsDisposed => true;
    /// <summary>基础版无进行中的脚本操作。</summary>
    public bool HasPendingWork => false;
    /// <summary>基础版不绑定脚本宿主。</summary>
    public void BindHost(IReportScriptHost? host) => throw Unavailable();
    /// <summary>基础版没有事件签名编译服务。</summary>
    public void ValidateEventHandler(string name) => throw Unavailable();
    /// <summary>基础版没有 C# 词法分析服务。</summary>
    public static void ValidateMethodName(string name) => throw Unavailable();
    /// <summary>基础版不运行初始化脚本。</summary>
    public object? InitialReturnValue => throw Unavailable();
    /// <summary>基础版没有可供切换的脚本执行上下文。</summary>
    public ReportExecutionContext Context { get => throw Unavailable(); set => throw Unavailable(); }
    /// <summary>基础版的内置表达式由基础求值器处理，显式 C# 求值始终拒绝。</summary>
    public object? Evaluate(string expression, CancellationToken cancellationToken = default) => throw Unavailable();
    /// <summary>异步返回缺失脚本组件的诊断。</summary>
    public Task<object?> EvaluateAsync(string expression, CancellationToken cancellationToken = default) =>
        Task.FromException<object?>(Unavailable());
    /// <summary>基础版无法调用脚本方法。</summary>
    public object? InvokeMethod(string name, object?[]? arguments, CancellationToken cancellationToken = default) => throw Unavailable();
    /// <inheritdoc />
    public void Dispose() { }
}

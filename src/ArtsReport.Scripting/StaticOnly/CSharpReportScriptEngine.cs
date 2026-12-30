namespace ArtsReport.Scripting;

/// <summary>基础版保留脚本接口用于二进制兼容。任何执行请求都明确报告能力缺失，不尝试加载编译器。</summary>
public sealed class CSharpReportScriptEngine : IReportScriptEngine
{
    /// <summary>静态构建不包含脚本提供程序，即使系统支持 JIT 或部署了外部宿主也不执行。</summary>
    internal static bool IsIncluded => false;

    /// <summary>基础版显式请求脚本时使用的统一错误。</summary>
    internal const string DynamicScriptUnavailable = "当前报表组件未安装 C# 脚本支持，请使用启用 ArtsReportEnableScripts 的版本。";

    /// <inheritdoc />
    public Task<object?> ExecuteAsync(string script, ScriptExecutionOptions options, CancellationToken cancellationToken = default) =>
        Task.FromException<object?>(new PlatformNotSupportedException(DynamicScriptUnavailable));

    /// <summary>基础版不创建脚本会话，返回明确的能力缺失错误。</summary>
    public Task<CSharpReportScriptSession> CreateSessionAsync(string script, ScriptExecutionOptions options, CancellationToken cancellationToken = default) =>
        Task.FromException<CSharpReportScriptSession>(new PlatformNotSupportedException(DynamicScriptUnavailable));
}

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>将本次脚本实际改变的状态带回调用端，失败时只返回诊断。</summary>
internal sealed class ScriptReply
{
    /// <summary>应答使用的协议版本。</summary>
    public int Version { get; init; }

    /// <summary>只在完整清理旧报表后回传父进程本次指定的随机值，防止旧回执被误判为重置成功。</summary>
    public string? ResetToken { get; init; }

    /// <summary>脚本、表达式或方法的返回值。</summary>
    public ScriptValue? Result { get; init; }

    /// <summary>脚本实际修改的运行参数，包括显式空值。</summary>
    public Dictionary<string, ScriptValue>? Parameters { get; init; }

    /// <summary>有变化时返回模板。</summary>
    public byte[]? Template { get; init; }

    /// <summary>脚本请求的刷新状态。</summary>
    public bool NeedRefresh { get; init; }

    /// <summary>脚本请求的中止状态。</summary>
    public bool Aborted { get; init; }

    /// <summary>失败时返回诊断，不传输异常对象或堆栈。</summary>
    public string? Error { get; init; }

    /// <summary>区分表达式错误与普通脚本错误。</summary>
    public bool ExpressionError { get; init; }
}

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>只含可序列化的值，不跨进程传递程序集、委托、连接或业务对象实例。</summary>
internal sealed class ScriptRequest
{
    /// <summary>端点必须使用相同的协议版本。</summary>
    public int Version { get; init; }

    /// <summary>当前操作。</summary>
    public required ScriptOperation Operation { get; init; }

    /// <summary>独立脚本、表达式或方法名。</summary>
    public required string Code { get; init; }

    /// <summary>首帧或模板变化时发送标准 JSON 模板。</summary>
    public byte[]? Template { get; init; }

    /// <summary>当前上下文，包含参数及分页状态。</summary>
    public required ScriptContextSnapshot Context { get; init; }

    /// <summary>仅在初始化和独立执行时解析显式注册的程序集。</summary>
    public string[] References { get; init; } = [];

    /// <summary>调用方法的实参。</summary>
    public ScriptValue[]? Arguments { get; init; }

    /// <summary>是否在布局遍历中，遍历时延迟同步模板，避免反复编码整张报表。</summary>
    public bool InLayout { get; init; }

    /// <summary>调用端当前是否在运行阶段。</summary>
    public bool Running { get; init; }

    /// <summary>调用端是否已请求刷新。</summary>
    public bool NeedRefresh { get; init; }

    /// <summary>报表是否已经中止。</summary>
    public bool Aborted { get; init; }

    /// <summary>执行超时。</summary>
    public TimeSpan Timeout { get; init; }

    /// <summary>沿用业务应用对日期及数字的区域设置。</summary>
    public required string Culture { get; init; }

    /// <summary>业务应用的界面区域设置。</summary>
    public required string UICulture { get; init; }
}

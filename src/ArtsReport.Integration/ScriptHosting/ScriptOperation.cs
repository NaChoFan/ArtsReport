namespace ArtsReport.Integration.ScriptHosting;

/// <summary>宿主协议仅支持显式脚本和单个报表会话的固定操作。</summary>
internal enum ScriptOperation
{
    /// <summary>独立执行一次可信脚本。</summary>
    Execute,
    /// <summary>编译模板并预检事件。</summary>
    Initialize,
    /// <summary>同步计算。</summary>
    Evaluate,
    /// <summary>异步计算。</summary>
    EvaluateAsync,
    /// <summary>调用脚本方法。</summary>
    Invoke,
    /// <summary>分派同步命名事件。</summary>
    Event,
    /// <summary>完成布局后同步脚本对模板的更改。</summary>
    EndLayout,
    /// <summary>解除本次数据表和活动脚本桥，仅保留脚本实例。</summary>
    Retain,
    /// <summary>释放已确认保留的整个会话，在健康进程中等待下一次初始化。</summary>
    Reset
}

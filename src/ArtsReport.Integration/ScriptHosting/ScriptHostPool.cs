namespace ArtsReport.Integration.ScriptHosting;

/// <summary>
/// 仅缓存完成重置的独占脚本进程。不同信任域及脚本内容不共享进程，池内不保留模板、会话或数据。
/// 可信脚本仍能访问进程静态资源，禁止用此功能为不可信代码提供隔离。
/// </summary>
internal static class ScriptHostPool
{
    private const int MaxIdle = 2;
    private const int IdleMilliseconds = 60_000;
    private static readonly object Gate = new();
    private static readonly Dictionary<(string Scope, string Script), (ScriptHostProcess Host, long Expires)> Idle = [];
    private static Timer? _sweep;

    /// <summary>空键或池中无匹配进程时创建新对象，首次有效请求才实际启动进程。</summary>
    /// <param name="key">宿主信任范围和脚本摘要。空值要求一次性进程。</param>
    /// <returns>已从池中移除的健康进程，租用期间绝不交给另一份报表。</returns>
    internal static ScriptHostProcess Rent((string Scope, string Script)? key)
    {
        if (key is null) return new();
        (ScriptHostProcess Host, long Expires) entry;
        lock (Gate)
        {
            if (!Idle.Remove(key.Value, out entry)) return new();
        }
        if (entry.Expires > Environment.TickCount64 && entry.Host.IsHealthy) return entry.Host;
        entry.Host.Dispose();
        return new();
    }

    /// <summary>仅接收已正常结束且独占的宿主，清理握手及实际关闭都在锁外执行。</summary>
    /// <param name="key">本次租用绑定的信任范围及脚本摘要，不能从脚本回执决定。</param>
    /// <param name="host">释放后调用方不得再发送任何请求。</param>
    internal static void Return((string Scope, string Script)? key, ScriptHostProcess host)
    {
        if (key is not null && host.TryReset())
        {
            lock (Gate)
            {
                if (Idle.Count < MaxIdle && !Idle.ContainsKey(key.Value))
                {
                    // 定时器不能捕获业务方 AsyncLocal 中的报表、用户身份或请求上下文。
                    _sweep ??= CreateTimer();
                    Idle.Add(key.Value, (host, Environment.TickCount64 + IdleMilliseconds));
                    return;
                }
            }
        }
        host.Dispose();
    }

    /// <summary>首次有空闲进程时创建清理器。父进程退出另由子进程的观察句柄兜底。</summary>
    /// <returns>不传播执行上下文的低频清理器。</returns>
    private static Timer CreateTimer()
    {
        if (ExecutionContext.IsFlowSuppressed()) return new(Sweep, null, 5000, 5000);
        using (ExecutionContext.SuppressFlow()) return new(Sweep, null, 5000, 5000);
    }

    /// <summary>移除过期租约，池为空时关闭定时器。不会访问正在运行脚本的进程。</summary>
    /// <param name="state">定时器保留参数，不传入业务数据。</param>
    private static void Sweep(object? state)
    {
        List<ScriptHostProcess>? expired = null;
        lock (Gate)
        {
            foreach (var (key, entry) in Idle)
            {
                if (entry.Expires > Environment.TickCount64) continue;
                Idle.Remove(key);
                (expired ??= []).Add(entry.Host);
            }
            if (Idle.Count == 0)
            {
                _sweep?.Dispose();
                _sweep = null;
            }
        }
        if (expired is not null)
            foreach (var host in expired) host.Dispose();
    }
}

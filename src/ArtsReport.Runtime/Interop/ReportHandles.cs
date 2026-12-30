namespace ArtsReport.Runtime.Interop;

/// <summary>使用非地址型句柄拒绝失效、重复销毁以及弹窗期间的重入调用。</summary>
internal static class ReportHandles
{
    private static readonly Dictionary<nint, ReportSession> Live = [];
    private static readonly HashSet<nint> Busy = [];
    private static nint _next;

    /// <summary>为新会话分配进程内递增句柄，不将托管指针交给调用方。</summary>
    /// <returns>进程退出前不会复用的标识。</returns>
    internal static nint Create()
    {
        lock (Live)
        {
            nint id = checked(++_next);
            Live.Add(id, new());
            return id;
        }
    }

    /// <summary>短锁只保护句柄表，脚本、I/O 和模态循环期间允许独立的报表继续工作。</summary>
    /// <param name="id">已创建的报表标识。</param>
    /// <param name="action">独占本次会话的操作。</param>
    internal static void Use(nint id, Action<ReportSession> action)
    {
        ReportSession session;
        lock (Live)
        {
            if (!Live.TryGetValue(id, out session!)) throw new ArgumentException("报表句柄无效。");
            if (!Busy.Add(id)) throw new InvalidOperationException("报表正在使用。");
        }
        try { action(session); }
        finally { lock (Live) Busy.Remove(id); }
    }

    /// <summary>仅释放空闲报表。收到无效或已销毁句柄时明确失败。</summary>
    /// <param name="id">已创建的报表标识。</param>
    internal static void Destroy(nint id)
    {
        ReportSession session;
        lock (Live)
        {
            if (Busy.Contains(id)) throw new InvalidOperationException("报表正在使用。");
            if (!Live.Remove(id, out session!)) throw new ArgumentException("报表句柄无效。");
        }
        session.Dispose();
    }
}

namespace ArtsReport.Desktop.Shared.Preview;

/// <summary>将报表、预览目标与其所属的界面线程绑定，并追踪尚未执行的更新。</summary>
/// <param name="owner">管理该窗口生命周期的注册表。</param>
/// <param name="report">需要同步刷新的报表。</param>
/// <param name="target">负责呈现新布局的窗口。</param>
/// <param name="dispatcher">创建预览窗口的界面线程上下文。</param>
internal sealed class PreviewRegistration(PreviewRegistry owner, Integration.Report report, IPreviewTarget target, SynchronizationContext dispatcher) : IDisposable
{
    /// <summary>获取该窗口对应的报表。</summary>
    internal Integration.Report Report { get; } = report;

    /// <summary>获取负责显示布局的预览窗口。</summary>
    internal IPreviewTarget Target { get; } = target;

    /// <summary>获取预览窗口的线程调度上下文。</summary>
    internal SynchronizationContext Dispatcher { get; } = dispatcher;

    /// <summary>获取尚未完成的刷新任务，仅允许注册表持锁读写。</summary>
    internal List<PreviewDispatchJob> Jobs { get; } = [];

    /// <summary>指示窗口是否仍接受新的刷新任务。</summary>
    internal bool Active { get; set; } = true;

    /// <summary>注销该窗口，并撤销尚未执行的更新。多次释放只注销一次。</summary>
    public void Dispose() => owner.Remove(this);
}

using Avalonia.Threading;

namespace ArtsReport.Avalonia.Services;

/// <summary>当界面线程没有同步上下文时，通过 Avalonia 的调度器向当前窗口投递异步刷新。</summary>
internal sealed class UiContext : SynchronizationContext
{
    /// <summary>将回调排入界面线程队列，不在调用方线程访问控件。</summary>
    /// <param name="callback">负责替换预览布局的回调。</param>
    /// <param name="state">调用方提供的调度状态，允许为空。</param>
    public override void Post(SendOrPostCallback callback, object? state) =>
        Dispatcher.UIThread.Post(() => callback(state));
}

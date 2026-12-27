using System.Windows.Threading;

namespace FastReport;

/// <summary>将旧模态调用留在 WPF 线程上，允许异步窗口初始化、刷新和关闭回调继续调度。</summary>
internal static class ModalDispatcher
{
    /// <summary>在应用 Dispatcher 上运行窗口操作；没有应用时允许当前 STA 上的独立打印操作。</summary>
    /// <param name="operation">负责显示窗口并等待关闭清理的产品入口。</param>
    /// <exception cref="InvalidOperationException">窗口调度已停止，或调用线程不能承载界面。</exception>
    internal static void Run(Func<Task> operation)
    {
        Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => Run(operation));
            return;
        }

        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("请在 WPF 应用或 STA 线程中打开报表窗口。");

        dispatcher ??= Dispatcher.CurrentDispatcher;
        if (dispatcher.HasShutdownStarted)
            throw new InvalidOperationException("窗口调度已停止。");

        // STA 测试宿主或启动期间可能尚未安装上下文，保证 await 仍回到创建窗口的线程。
        SynchronizationContext? previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            Task pending = operation();
            if (!pending.IsCompleted)
            {
                var frame = new DispatcherFrame();
                pending.ConfigureAwait(false).GetAwaiter().OnCompleted(() => frame.Continue = false);
                Dispatcher.PushFrame(frame);
                if (!pending.IsCompleted) throw new InvalidOperationException("报表完成前窗口调度已停止。");
            }
            pending.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}

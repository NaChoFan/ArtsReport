using ArtsReport.Layout;
using ArtsReport.Desktop.Shared.Preview;

namespace ArtsReport.WinForms.ProductTests.Preview;

// 使用真实产品注册/派发代码和手动同步上下文，不构造Form、Control或WebView。
internal static class RefreshRegistryChecks
{
    internal static async Task<int> RunAsync(ArtsReport.Integration.Report report, ReportLayoutDocument layout)
    {
        int checks = 0;
        void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); checks++; }
        PreviewRegistry registry = new();
        await registry.RefreshAsync(report, layout, CancellationToken.None); checks++;
        ManualContext context = new();
        FakeTarget target = new();
        using (registry.Register(report, target, context))
        {
            var update = registry.RefreshAsync(report, layout, CancellationToken.None);
            Check(!update.IsCompleted && target.Calls == 0, "刷新未等待原UI上下文。");
            context.Pump(); await update;
            Check(target.Calls == 1 && ReferenceEquals(target.Layout, layout), "未按原布局完整通知已有目标。");
        }
        var closedUpdate = registry.RefreshAsync(report, layout, CancellationToken.None);
        await closedUpdate;
        Check(target.Calls == 1 && context.Count == 0, "无活动窗口时仍派发UI操作。");

        FakeTarget closing = new();
        var registration = registry.Register(report, closing, context);
        var queued = registry.RefreshAsync(report, layout, CancellationToken.None);
        registration.Dispose(); await queued;
        context.Pump(); Check(closing.Calls == 0, "关窗后的迟到队列仍访问目标。");
        registration.Dispose(); checks++; // 重复注销是幂等操作。

        FakeTarget canceled = new();
        using (registry.Register(report, canceled, context))
        using (CancellationTokenSource stop = new())
        {
            var queuedCancel = registry.RefreshAsync(report, layout, stop.Token);
            stop.Cancel();
            try { await queuedCancel; throw new Exception("排队取消未拒绝。"); }
            catch (OperationCanceledException) { checks++; }
            context.Pump(); Check(canceled.Calls == 0, "取消后的队列仍访问目标。");
        }

        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTarget running = new() { Work = () => finish.Task };
        var runningRegistration = registry.Register(report, running, context);
        var runningUpdate = registry.RefreshAsync(report, layout, CancellationToken.None);
        context.Pump(); Check(running.Calls == 1 && !runningUpdate.IsCompleted, "异步替换没有等实际完成。");
        runningRegistration.Dispose();
        Check(!runningUpdate.IsCompleted, "关窗把已经开始的操作提前报完成，会使调用方过早释放Report。");
        finish.SetResult(); await runningUpdate; checks++;

        using (CancellationTokenSource stop = new())
        {
            TaskCompletionSource late = new(TaskCreationOptions.RunContinuationsAsynchronously);
            FakeTarget ignoring = new() { Work = () => late.Task };
            using var entry = registry.Register(report, ignoring, context);
            var operation = registry.RefreshAsync(report, layout, stop.Token);
            context.Pump(); stop.Cancel();
            Check(!operation.IsCompleted, "运行中的取消被伪装成操作已退出。");
            late.SetResult(); await operation; checks++;
        }

        FakeTarget failed = new() { Work = () => Task.FromException(new InvalidOperationException("替换失败")) };
        using (registry.Register(report, failed, context))
        {
            var operation = registry.RefreshAsync(report, layout, CancellationToken.None); context.Pump();
            try { await operation; throw new Exception("目标失败被吞掉。"); }
            catch (InvalidOperationException error) when (error.Message == "替换失败") { checks++; }
        }
        FakeTarget rejected = new();
        using (registry.Register(report, rejected, new RejectingContext()))
        {
            try { await registry.RefreshAsync(report, layout, CancellationToken.None); throw new Exception("调度失败被吞掉。"); }
            catch (InvalidOperationException error) when (error.Message == "调度失败") { checks++; }
            Check(rejected.Calls == 0, "拒绝调度后仍访问目标。");
        }

        FakeTarget first = new(), second = new();
        using (registry.Register(report, first, context))
        using (registry.Register(report, second, context))
        {
            var both = registry.RefreshAsync(report, layout, CancellationToken.None);
            Check(context.Count == 2, "同报表多个活动预览没有全部收到通知。");
            context.Pump(); await both;
            Check(first.Calls == 1 && second.Calls == 1 && ReferenceEquals(first.Layout, second.Layout), "多个目标混入不同布局批次。");
        }
        using CancellationTokenSource preCanceled = new(); preCanceled.Cancel();
        try { await registry.RefreshAsync(report, layout, preCanceled.Token); throw new Exception("无窗口预取消未拒绝。"); }
        catch (OperationCanceledException) { checks++; }
        return checks;
    }

    private sealed class FakeTarget : IPreviewTarget
    {
        internal int Calls { get; private set; }
        internal ReportLayoutDocument? Layout { get; private set; }
        internal Func<Task> Work { get; init; } = () => Task.CompletedTask;
        public Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token)
        { Calls++; Layout = layout; return Work(); }
    }

    private sealed class ManualContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
        internal int Count { get { lock (_queue) return _queue.Count; } }
        public override void Post(SendOrPostCallback callback, object? state) { lock (_queue) _queue.Enqueue((callback, state)); }
        internal void Pump()
        {
            while (true)
            {
                (SendOrPostCallback Callback, object? State) item;
                lock (_queue) { if (!_queue.TryDequeue(out item)) return; }
                item.Callback(item.State);
            }
        }
    }

    private sealed class RejectingContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => throw new InvalidOperationException("调度失败");
    }
}

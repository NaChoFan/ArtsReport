namespace ArtsReport.Tests.Fixtures;

/// <summary>测试控制端也使用专用线程，避免xUnit并发上下文迟到后把“并发拒绝”错误测成顺序调用。</summary>
internal static class ConcurrentTestControl
{
    // 用普通无UI宿主线程发起用户脚本，避免它的await意外捕获xUnit的并发同步上下文。
    internal static Task<T> RunOnHostThreadAsync<T>(Func<T> action) => Task.Factory.StartNew(action,
        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    internal static Task RunAsync(ManualResetEventSlim entered, ManualResetEventSlim release, Func<Task> action) =>
        Task.Factory.StartNew(async () =>
        {
            try
            {
                if (!entered.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("受测操作未进入测试控制点。");
                await action();
            }
            finally { release.Set(); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
}

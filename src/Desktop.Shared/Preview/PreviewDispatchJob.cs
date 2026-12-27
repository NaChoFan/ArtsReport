using ArtsReport.Layout;

namespace ArtsReport.Desktop.Shared.Preview;

/// <summary>负责一次跨线程预览刷新，区分尚可撤销的排队状态与已经开始的更新。</summary>
/// <param name="registration">接收本次布局的窗口注册信息。</param>
/// <param name="layout">需要在窗口中呈现的已准备页面。</param>
/// <param name="token">刷新总流程提供的取消令牌。</param>
internal sealed class PreviewDispatchJob(PreviewRegistration registration, ReportLayoutDocument layout, CancellationToken token)
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _state; // 0排队；1已进入目标；2排队已撤销，回调以后到达也不能访问目标。

    /// <summary>获取通知调用方更新结果的任务。</summary>
    internal Task Completion => _completion.Task;

    /// <summary>窗口关闭时跳过尚未执行的更新，并通知调用方正常结束。</summary>
    internal void SkipQueued()
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 0) _completion.TrySetResult();
    }
    /// <summary>处理调用方取消，将尚未执行的更新标记为已取消。</summary>
    internal void CancelQueued()
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 0) _completion.TrySetCanceled(token);
    }
    /// <summary>将本次刷新投递到界面线程，投递失败时反馈给调用方。</summary>
    internal void Post()
    {
        if (Volatile.Read(ref _state) != 0) return;
        try { registration.Dispatcher.Post(async _ => await RunAsync(), null); }
        catch (Exception error)
        {
            if (Interlocked.CompareExchange(ref _state, 2, 0) == 0) _completion.TrySetException(error);
        }
    }
    /// <summary>仅在首次成功取得执行权时更新目标窗口。</summary>
    private async Task RunAsync()
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0) return;
        try
        {
            token.ThrowIfCancellationRequested();
            await registration.Target.ReplaceAsync(layout, token);
            _completion.TrySetResult();
        }
        catch (OperationCanceledException error) { _completion.TrySetCanceled(error.CancellationToken); }
        catch (Exception error) { _completion.TrySetException(error); }
    }
}

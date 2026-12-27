using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Layout;

namespace ArtsReport.Desktop.Runtime.Preview;

// 已开始的刷新必须等实际结束后才能释放Report；关闭只撤销队列和取消渲染。
internal sealed class PreviewSession(CancellationToken token, Func<ReportLayoutDocument, CancellationToken, Task> replace) : IPreviewTarget, IDisposable
{
    private readonly CancellationTokenSource _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
    private readonly List<Task> _pending = [];
    internal bool IsClosed { get; private set; }
    public Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken cancellationToken)
    {
        if (IsClosed) return Task.CompletedTask;
        _pending.RemoveAll(task => task.IsCompleted);
        Task update = ReplaceCoreAsync(layout, cancellationToken); _pending.Add(update); return update;
    }
    private async Task ReplaceCoreAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, token);
        await replace(layout, linked.Token);
    }
    internal void Close() { IsClosed = true; _lifetime.Cancel(); }
    internal async Task DrainAsync()
    {
        // 每个刷新调用者接收自己的异常；此处只保证关闭窗口不会提前释放共享报表。
        foreach (var task in _pending.ToArray())
            try { await task; } catch (Exception) { }
    }
    public void Dispose() { Close(); _lifetime.Dispose(); }
}

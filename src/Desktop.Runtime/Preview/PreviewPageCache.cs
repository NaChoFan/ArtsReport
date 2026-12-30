using ArtsReport.Layout;

namespace ArtsReport.Desktop.Runtime.Preview;

/// <summary>窗口独立的按需预览。所有状态均在界面线程操作，刷新与翻页串行渲染。</summary>
/// <typeparam name="TImage">平台的图像类型，持有原生资源时由缓存释放。</typeparam>
/// <typeparam name="TPage">平台视图绑定的物理页项。</typeparam>
/// <param name="create">为每个物理页创建不持有图像的页码项。</param>
/// <param name="render">按布局及物理页下标生成单张预览位图。</param>
internal sealed class PreviewPageCache<TImage, TPage>(
    Func<int, TPage> create,
    Func<ReportLayoutDocument, int, CancellationToken, Task<TImage>> render)
    where TImage : class
    where TPage : PreviewPageItem<TImage>
{
    private const int Capacity = 3;
    private readonly LinkedList<TPage> _recent = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ReportLayoutDocument? _layout;
    private CancellationTokenSource? _navigation, _replacement;

    /// <summary>当前布局的所有页码，未访问的页不持有位图。</summary>
    internal IReadOnlyList<TPage> Pages { get; private set; } = [];

    /// <summary>立即反映用户所选页码，解码失败则回退到上一次成功页。</summary>
    internal TPage? Selected { get; private set; }

    /// <summary>正在等待当前目标页完成时，宿主应暂时禁用输出。</summary>
    internal bool Loading => Selected is { Image: null };

    /// <summary>最近一次翻页错误，下一次跳转自动清除。</summary>
    internal string? Error { get; private set; }

    /// <summary>用户继续进行其他操作后，由新的状态消息接替翻页错误。</summary>
    internal void DismissError() => Error = null;

    /// <summary>窗口关闭后需等待在途的翻页任务退出再释放报表。</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>只解码目标页。断打或恢复失败时保留之前的布局及位图，整单刷新由调用方先清空。</summary>
    /// <param name="layout">完整的目标布局。</param>
    /// <param name="index">优先显示的页码，超出范围时取最近一页。</param>
    /// <param name="current">提交前验证窗口和准备批次仍然有效。</param>
    /// <param name="token">外部取消令牌。</param>
    /// <returns>新布局是否实际生效。</returns>
    internal async Task<bool> ReplaceAsync(ReportLayoutDocument layout, int index, Func<bool> current, CancellationToken token)
    {
        _replacement?.Cancel();
        _navigation?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _replacement = request;
        TImage? image = null;
        try
        {
            var pages = Enumerable.Range(0, layout.Pages.Count).Select(create).ToArray();
            TPage? first = pages.Length == 0 ? null : pages[Math.Clamp(index, 0, pages.Length - 1)];
            if (first is not null) image = await RenderAsync(layout, first.Index, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!current()) return false;
            ReleasePages();
            _layout = layout;
            Pages = pages;
            Selected = first;
            if (first is not null)
            {
                _recent.AddFirst(first);
                first.Image = image;
                image = null;
            }
            return true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            if (ReferenceEquals(_replacement, request)) _replacement = null;
            (image as IDisposable)?.Dispose();
        }
    }

    /// <summary>命中缓存立即切页。连续跳页只跟踪最新目标，丢弃未完成的旧请求。</summary>
    /// <param name="page">当前页码集合中的目标页。</param>
    /// <param name="token">窗口生命周期。</param>
    /// <param name="notify">异步解码完成后更新视图和命令。</param>
    internal void Navigate(TPage page, CancellationToken token, Action notify)
    {
        if (page == Selected || _replacement is not null || token.IsCancellationRequested ||
            (uint)page.Index >= (uint)Pages.Count || !ReferenceEquals(Pages[page.Index], page)) return;
        _navigation?.Cancel();
        Selected = page;
        Error = null;
        if (page.Image is not null)
        {
            _recent.Remove(page);
            _recent.AddFirst(page);
        }
        else if (Pending.IsCompleted) Pending = NavigateAsync(token, notify);
    }

    /// <summary>串行合并跳页。解码器不响应取消时等待其返回并释放结果，再处理最新请求。</summary>
    private async Task NavigateAsync(CancellationToken token, Action notify)
    {
        await Task.Yield();
        while (Selected is { Image: null } page && _layout is { } layout && !token.IsCancellationRequested)
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
            _navigation = request;
            try
            {
                var image = await RenderAsync(layout, page.Index, request.Token);
                if (request.IsCancellationRequested)
                {
                    (image as IDisposable)?.Dispose();
                    continue;
                }
                if (_recent.Count == Capacity)
                {
                    _recent.Last!.Value.Image = null;
                    _recent.RemoveLast();
                }
                _recent.AddFirst(page);
                page.Image = image;
            }
            catch (Exception error)
            {
                if (request.IsCancellationRequested) continue;
                Selected = _recent.First!.Value;
                Error = $"翻页失败，{error.Message}";
            }
            finally { _navigation = null; }
            notify();
        }
    }

    /// <summary>限制同一窗口最多渲染一页，防止刷新与未结束的翻页同时占用解码资源。</summary>
    private async Task<TImage> RenderAsync(ReportLayoutDocument layout, int index, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try { return await render(layout, index, token); }
        finally { _gate.Release(); }
    }

    /// <summary>关闭窗口或开始重新取数后撤销所有请求，禁止旧图重新出现。</summary>
    internal void Clear()
    {
        _replacement?.Cancel();
        _navigation?.Cancel();
        ReleasePages();
    }

    /// <summary>解除所有页码和图像引用，并归还平台位图资源。</summary>
    private void ReleasePages()
    {
        _layout = null;
        Selected = null;
        Error = null;
        Pages = [];
        foreach (var page in _recent) page.Image = null;
        _recent.Clear();
    }
}

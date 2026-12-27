using ArtsReport.Layout;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Core;
using ArtsReport.Integration;

namespace ArtsReport.WinForms.Views;

// 产品原生分页窗体，图像与渲染任务由本窗体拥有，不把UI算法交给调用方。
internal sealed class NativePreviewForm : Form, IPreviewTarget
{
    private readonly Integration.Report _report;
    private ReportLayoutDocument _full;
    private ReportLayoutDocument _layout;
    private PrintContinuation? _continuation;
    private readonly PreviewExportOptions _options = new();
    private readonly Button _export = new() { Text = "导出…", AutoSize = true, Enabled = false };
    private readonly Button _print = new() { Text = "打印…", AutoSize = true, Enabled = false };
    private readonly Button _resume = new() { Text = "断打…", AutoSize = true, Enabled = false };
    private readonly Button _restore = new() { Text = "恢复整单", AutoSize = true, Visible = false };
    private bool _busy;
    private readonly CancellationTokenSource _lifetime;
    private readonly PictureBox _image = new() { SizeMode = PictureBoxSizeMode.AutoSize };
    private readonly Button _previous = new() { Text = "上一页", AutoSize = true };
    private readonly Button _next = new() { Text = "下一页", AutoSize = true };
    private readonly Button _refresh = new() { Text = "刷新数据", AutoSize = true };
    private readonly Label _page = new() { AutoSize = true, Padding = new Padding(8) };
    private int _index;
    private long _version;
    private bool _closed, _refreshing, _hasFrame;
    private readonly bool _canRefresh;
    private readonly List<Task> _renders = [];
    private Task _refreshTask = Task.CompletedTask;
    internal Task Rendering => Task.WhenAll(_renders.Append(_refreshTask));
    internal Exception? Failure { get; private set; }

    internal NativePreviewForm(Integration.Report report, ReportLayoutDocument layout, CancellationToken token)
    {
        _report = report; _full = _layout = layout; _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Text = "ArtsReport · 报表预览"; StartPosition = FormStartPosition.CenterParent;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(1050, area.Width), Math.Min(850, area.Height));
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        toolbar.Controls.AddRange([_previous, _next, _refresh, _export, _print, _resume, _restore, _page]);
        if (!report.HasPreviewPrinter) _print.Text = "打印服务未启用";
        try { _ = report.Document; _canRefresh = !report.IsLoadPrepared; }
        catch (InvalidOperationException) { _refresh.Enabled = false; _refresh.Text = "FPX快照不可刷新"; }
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = SystemColors.AppWorkspace };
        viewport.Controls.Add(_image); Controls.Add(viewport); Controls.Add(toolbar);
        Shown += async (_, _) =>
        {
            // 令牌可能在原生句柄创建前取消，当时回调无法投递Close；首次显示补查，避免挂住调用方。
            if (_lifetime.IsCancellationRequested) { Close(); return; }
            await StartRenderAsync();
        };
        _previous.Click += async (_, _) => { _index--; await StartRenderAsync(); };
        _next.Click += async (_, _) => { _index++; await StartRenderAsync(); };
        _refresh.Click += async (_, _) => await (_refreshTask = RefreshFromButtonAsync());
        _export.Click += async (_, _) => await Track(RunAsync(ExportAsync));
        _print.Click += async (_, _) => await Track(RunAsync(PrintAsync));
        _resume.Click += async (_, _) => await Track(RunAsync(ContinueAsync));
        _restore.Click += async (_, _) => await Track(RunAsync(() => ShowLayoutAsync(_full, null, _version)));
    }

    internal void RequestCancellation()
    {
        if (!IsDisposed && IsHandleCreated)
        {
            try { BeginInvoke(new Action(Close)); }
            catch (InvalidOperationException) when (IsDisposed || Disposing) { /* 正常关窗竞态，不发起额外窗口。 */ }
        }
    }

    private Task Track(Task task)
    {
        _renders.RemoveAll(item => item.IsCompleted);
        _renders.Add(task);
        return task;
    }

    private Task StartRenderAsync() => Track(RenderPageAsync(++_version, _layout, _index));
    private async Task RenderPageAsync(long version, ReportLayoutDocument layout, int index)
    {
        SetRendering();
        Image? bitmap = null;
        try
        {
            bitmap = await CreateFrameAsync(layout, index, _lifetime.Token);
            if (_closed || version != _version || _lifetime.IsCancellationRequested) return;
            Publish(layout, index, bitmap); bitmap = null;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (version == _version && !_closed) { Failure = error; Close(); } }
        finally
        {
            bitmap?.Dispose();
            if (!_closed && version == _version) UpdateNavigation();
        }
    }

    /// <summary>只接受调用方完整准备的布局，先生成当前页再一次替换，不重入Prepare或打开窗口。</summary>
    public Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token)
        => Track(ReplaceCoreAsync(layout, token));

    private async Task ReplaceCoreAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_closed) return;
        long version = ++_version;
        int index = layout.Pages.Count == 0 ? 0 : Math.Clamp(_index, 0, layout.Pages.Count - 1);
        SetRendering();
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        _refresh.Enabled = false;
        Image? bitmap = null;
        try
        {
            bitmap = await CreateFrameAsync(layout, index, operation.Token);
            if (_closed) { token.ThrowIfCancellationRequested(); return; }
            if (version != _version) throw new InvalidOperationException("预览更新已被新操作替代。");
            operation.Token.ThrowIfCancellationRequested();
            // UI线程内没有await的提交段，布局/页码/图像不能分别来自两个准备批次。
            _full = layout;
            _continuation = null;
            Publish(layout, index, bitmap); bitmap = null;
        }
        catch (OperationCanceledException) when (_closed && !token.IsCancellationRequested) { }
        catch
        {
            if (!_closed && version == _version) ClearFrame("刷新未完成，已停止显示旧页；可以重试。");
            throw;
        }
        finally { bitmap?.Dispose(); if (!_closed && version == _version) UpdateNavigation(); }
    }

    private async Task<Image?> CreateFrameAsync(ReportLayoutDocument layout, int index, CancellationToken token)
    {
        if (layout.Pages.Count == 0) return null;
        using var stream = new MemoryStream(await _report.RenderPageAsync(layout, index, token));
        using Image decoded = Image.FromStream(stream);
        return new Bitmap(decoded); // 脱离流，避免GDI图像延后读取已释放输入。
    }

    private void Publish(ReportLayoutDocument layout, int index, Image? bitmap)
    {
        var old = _image.Image;
        _layout = layout; _index = index; _image.Image = bitmap; _hasFrame = layout.Pages.Count > 0;
        _page.Text = _hasFrame ? $"第 {index + 1} / {layout.Pages.Count} 页" : "报表没有页面。";
        _restore.Visible = _continuation is not null;
        if (_report.HasPreviewPrinter) _print.Text = _continuation is null ? "打印…" : "打印新增…";
        if (_continuation is { } settings)
            _page.Text += $"  ·  断打  已跳过 {settings.SkipRows} 条，起点 {settings.GetStartMillimeters():0.###} mm";
        old?.Dispose();
    }

    private void ClearFrame(string message)
    {
        _version++; _hasFrame = false;
        var old = _image.Image; _image.Image = null; old?.Dispose();
        SetRendering();
        _page.Text = message;
        _refresh.Enabled = _canRefresh && !_refreshing;
    }

    /// <summary>生成新位图期间，不允许根据尚未替换的旧页发起输出。</summary>
    private void SetRendering()
    {
        _previous.Enabled = _next.Enabled = _export.Enabled = _print.Enabled = _resume.Enabled = _restore.Enabled = false;
        _refresh.Enabled = false;
    }

    /// <summary>显示当前页可执行的操作。历史准备文件可以输出，但不能重排。</summary>
    private void UpdateNavigation()
    {
        bool ready = !_busy && !_refreshing && !_lifetime.IsCancellationRequested;
        bool current = ready && _hasFrame && ReferenceEquals(_full, _report.PreparedPages);
        _previous.Enabled = current && _index > 0;
        _next.Enabled = current && _index + 1 < _layout.Pages.Count;
        _refresh.Enabled = ready && _canRefresh;
        _export.Enabled = current;
        _print.Enabled = current && _report.HasPreviewPrinter;
        _resume.Enabled = current && _canRefresh && ContinuationDraft.FindFirstRow(_full) is not null;
        _restore.Enabled = current && _continuation is not null;
    }

    /// <summary>串行业务操作，关窗取消时不再显示错误窗口。</summary>
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy || _closed || !_hasFrame || _refreshing) return;
        _busy = true;
        UpdateNavigation();
        long version = _version;
        try
        {
            // 先让调用方登记待完成任务，再进入文件选择或打印确认的嵌套消息循环。
            await Task.Yield();
            if (!_closed && version == _version && !_lifetime.IsCancellationRequested) await action();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!_closed) MessageBox.Show(this, error.Message, "报表预览", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
            if (!_closed) UpdateNavigation();
        }
    }

    /// <summary>文件对话框打开前锁定用户看到的布局，保存时检查它仍属于当前准备批次。</summary>
    private async Task ExportAsync()
    {
        var layout = _layout;
        string? path = PreviewSettingsDialog.PickExportPath(this, _options, _continuation is not null);
        if (path is not null && !_closed) await _options.ExportAsync(_report, layout, path, _lifetime.Token);
    }

    /// <summary>确认打印范围后只提交一次，宿主拒绝时展示其原因。</summary>
    private async Task PrintAsync()
    {
        var layout = _layout;
        string range = _continuation is null ? "整单" : "断打新增内容";
        if (MessageBox.Show(this, $"确认打印{range}，共 {layout.Pages.Count} 页？", "打印确认",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK || _closed) return;
        var result = await _report.PrintPreviewAsync(layout, _lifetime.Token);
        if (!_closed) MessageBox.Show(this, result.Message, result.Success ? "打印已提交" : "未提交打印");
    }

    /// <summary>用整单首个明细带建议纸面位置，仅重排并展示新增范围。</summary>
    private async Task ContinueAsync()
    {
        long version = _version;
        var first = ContinuationDraft.FindFirstRow(_full);
        var settings = PreviewSettingsDialog.ReadContinuation(this, new(_continuation, first));
        if (settings is null || _closed || version != _version) return;
        var token = _lifetime.Token;
        var layout = await Task.Run(() => _report.PrepareContinuationAsync(settings, token), token);
        await ShowLayoutAsync(layout, settings, version);
    }

    /// <summary>首张图像完成才切换当前页集。失败、取消或刷新时不发布迟到的断打页。</summary>
    private async Task ShowLayoutAsync(ReportLayoutDocument layout, PrintContinuation? settings, long version)
    {
        if (_closed || version != _version) return;
        var image = await CreateFrameAsync(layout, 0, _lifetime.Token)
            ?? throw new InvalidOperationException("没有可预览的页面。");
        if (_closed || version != _version || _lifetime.IsCancellationRequested || !ReferenceEquals(_full, _report.PreparedPages))
        {
            image.Dispose();
            return;
        }
        _continuation = settings;
        Publish(layout, 0, image);
    }

    private async Task RefreshFromButtonAsync()
    {
        if (_refreshing || _closed) return;
        _refreshing = true; _refresh.Enabled = false;
        ClearFrame("正在重新取数并刷新…");
        try { await _report.RefreshAsync(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_closed) ClearFrame("刷新失败：" + error.Message + "；可以重试。"); }
        finally
        {
            _refreshing = false;
            if (!_closed) { _refresh.Enabled = true; UpdateNavigation(); }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closed = true; _version++;
        try { _lifetime.Cancel(); }
        catch (Exception error) { Failure ??= error; }
        try { _image.Image?.Dispose(); }
        catch (Exception error) { Failure ??= error; }
        finally { _image.Image = null; base.OnFormClosed(e); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _lifetime.Dispose();
        base.Dispose(disposing);
    }
}

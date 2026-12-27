using System.ComponentModel;
using Avalonia.Media.Imaging;
using ArtsReport.Core;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using EngineReport = ArtsReport.Integration.Report;

namespace ArtsReport.Avalonia.Preview;

/// <summary>管理一个业务预览窗口。完整解码后才切换页集，打印与导出只能使用当前已展示的布局。</summary>
internal sealed class PreviewModel : INotifyPropertyChanged, IDisposable
{
    private readonly EngineReport _report;
    private readonly Func<string, Task<string?>> _selectPath;
    private readonly Func<string, Task<bool>> _confirm;
    private readonly CancellationTokenSource _lifetime;
    private CancellationTokenSource? _operation;
    private ReportLayoutDocument? _full, _current;
    private PrintContinuation? _active;
    private PreviewPage? _selected;
    private bool _busy, _loading, _closed;
    private int _version;

    /// <summary>绑定宿主的报表、文件选择和确认交互。只检查模板是否存在，不查询设备。</summary>
    /// <param name="report">持有整单快照和打印策略的报表。</param>
    /// <param name="selectPath">按扩展名选择本地保存位置，取消时返回空。</param>
    /// <param name="confirm">确认即将提交的打印范围。</param>
    /// <param name="token">外部取消预览的令牌。</param>
    internal PreviewModel(EngineReport report, Func<string, Task<string?>> selectPath, Func<string, Task<bool>> confirm,
        CancellationToken token)
    {
        _report = report;
        _selectPath = selectPath;
        _confirm = confirm;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        try { _ = report.Document; HasTemplate = !report.IsLoadPrepared; }
        catch (InvalidOperationException) { HasTemplate = false; }
    }

    /// <summary>当前选中页，整单刷新尽量保持原页码，断打后回到第一张纸。</summary>
    public PreviewPage? SelectedPage
    {
        get => _selected;
        set
        {
            if (value == _selected || value is null && Pages.Count != 0) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new(nameof(SelectedPage)));
        }
    }

    /// <summary>只包含同一批次完整生成的页面，刷新失败时为空。</summary>
    public IReadOnlyList<PreviewPage> Pages { get; private set; } = [];

    /// <summary>每个窗口独立的导出选项，不随报表模板保存。</summary>
    public PreviewExportOptions ExportSettings { get; } = new();

    /// <summary>复用产品导出器提供的格式集合，由视图绑定下拉选择。</summary>
    public IReadOnlyList<RenderFormat> Formats => PreviewExportOptions.Formats;

    /// <summary>上一次命令真实结束时完成的任务，用于延迟释放报表。</summary>
    internal Task PendingOperation { get; private set; } = Task.CompletedTask;

    /// <summary>只在编辑断打设置时存在。暂存值不影响当前已确认的布局。</summary>
    public ContinuationDraft? Draft { get; private set; }

    /// <summary>窗口是否持有原始业务模板。历史准备文件不能单独用于重新取数。</summary>
    public bool HasTemplate { get; }

    /// <summary>只有显式注入的打印策略允许提交打印。</summary>
    public bool HasPrinter => _report.HasPreviewPrinter;

    /// <summary>没有打印策略时直接说明原因，断打时突出已缩小的输出范围。</summary>
    public string PrintCaption => !HasPrinter ? "打印服务未启用" : IsContinuation ? "打印新增…" : "打印…";

    /// <summary>窗口未关闭且无交互或页面替换正在进行时允许下一步操作。</summary>
    public bool Ready => !_closed && !_busy && !_loading && !_lifetime.IsCancellationRequested;

    /// <summary>正在编辑定位参数时，禁止直接输出未经确认的旧页。</summary>
    public bool IsEditing => Draft is not null;

    /// <summary>刷新失败后也允许通过重新取数恢复预览。</summary>
    public bool CanRefresh => Ready && HasTemplate && !IsEditing;

    /// <summary>预览页、整单缓存和所选布局一致时，允许导出和选择布局。</summary>
    public bool CanOutput => Ready && !IsEditing && HasCurrentPages;

    /// <summary>允许操作已显示的整单或断打布局，前提是有业务模板及实际排版的数据带。</summary>
    public bool CanContinue => CanOutput && HasTemplate && !_report.IsLoadPrepared && FirstRow is not null;

    /// <summary>当前布局稳定且打印服务可用时，才允许打开打印确认框。</summary>
    public bool CanPrint => HasPrinter && CanOutput;

    /// <summary>是否显示恢复整单操作及本次起印位置。</summary>
    public bool IsContinuation => _active is not null;

    /// <summary>只展示已经成功生成的断打范围，不读取未确认的草稿。</summary>
    public string Summary => _active is null ? "" :
        $"断打预览 · 已跳过 {_active.SkipRows} 条 · 起印点距纸顶 {_active.GetStartMillimeters():0.###} 毫米 · 只输出新增记录";

    /// <summary>当前操作进度或可供用户修正的失败原因。</summary>
    public string Status { get; private set; } = "";

    /// <summary>只从完整布局提取首条明细作为定位参考，切换断打方式不重复偏移。</summary>
    private LayoutBand? FirstRow => ContinuationDraft.FindFirstRow(_full);

    /// <summary>文件选择、打印确认和异步重排返回后重新验证原整单仍为当前批次。</summary>
    private bool HasCurrentPages => !_closed && Pages.Count > 0 && _current is not null && ReferenceEquals(_full, _report.PreparedPages);

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>首次显示与外部刷新共用。先使旧布局失效，再准备新页面，任何失败都不恢复旧批次输出。</summary>
    /// <param name="layout">宿主最新整单的完整布局。</param>
    /// <param name="token">取消页面生成的会话令牌。</param>
    /// <returns>所有候选位图已发布或全部回收的任务。</returns>
    internal async Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        if (_closed) return;
        int index = IsContinuation ? 0 : Pages.ToList().IndexOf(_selected!);
        int version = ++_version;
        _loading = true;
        _operation?.Cancel();
        Clear();
        Status = "正在准备预览…";
        Notify();
        try
        {
            await DisplayAsync(layout, null, index, token);
            if (version == _version) Status = HasTemplate ? "已显示整单。" : "历史预处理快照未加载业务模板，不能重新取数或断打。";
        }
        catch
        {
            if (version == _version) Status = "刷新失败，旧页已清除。";
            throw;
        }
        finally
        {
            if (version == _version) { _loading = false; Notify(); }
        }
    }

    /// <summary>按当前布局建立一次性参数草稿，取消前不允许输出。</summary>
    public void BeginEdit()
    {
        if (!CanContinue) return;
        Draft = new(_active, FirstRow);
        Status = "预览后请核对纸面起印位置。";
        Notify();
    }

    /// <summary>取消正在准备的断打或丢弃未提交的草稿，保留上次成功显示的布局。</summary>
    public void CancelEdit()
    {
        if (!IsEditing) return;
        Draft = null;
        _operation?.Cancel();
        Status = "已取消断打设置，预览未变。";
        Notify();
    }

    /// <summary>从当前业务模板重排，只有新页面全部完成才允许后续打印与导出。</summary>
    public void ApplyContinuation()
    {
        if (!Ready || Draft is not { } draft || !HasCurrentPages) return;
        Run("断打预览", async token =>
        {
            var settings = draft.Read();
            var layout = await Task.Run(() => _report.PrepareContinuationAsync(settings, token), token);
            if (layout.Pages.Count == 0) throw new InvalidOperationException("没有可断打的新增记录。");
            await DisplayAsync(layout, settings, 0, token);
            return "请核对纸面起点和新增记录。";
        });
    }

    /// <summary>直接恢复本批次的完整布局，无需重新取数。</summary>
    public void Restore()
    {
        if (!CanOutput || !IsContinuation || _full is not { } layout) return;
        Run("恢复整单", async token =>
        {
            await DisplayAsync(layout, null, 0, token);
            return "已恢复整单。";
        });
    }

    /// <summary>触发宿主刷新。刷新注册表将回调本窗口，不能将该次回调视为取消自身的外部操作。</summary>
    public void Refresh()
    {
        if (!CanRefresh) return;
        Run("刷新", async token =>
        {
            try
            {
                await _report.RefreshAsync(token);
                return _report.NeedRefresh ? "已更新，仍有后续刷新请求。" : "刷新完成，已显示整单。";
            }
            catch
            {
                Clear();
                throw;
            }
        }, refreshing: true);
    }

    /// <summary>选择本地路径后导出已显示页面。取消选择或对话框期间发生刷新时不写文件。</summary>
    public void Export()
    {
        if (!CanOutput) return;
        var layout = _current!;
        Run("导出", async token =>
        {
            string? path = await _selectPath(ExportSettings.Extension);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path)) return "已取消导出。";
            await ExportSettings.ExportAsync(_report, layout, path, token);
            return $"已导出至 {path}";
        });
    }

    /// <summary>明确提示将提交的范围和页数，只有用户确认且布局仍有效时才调用宿主打印策略。</summary>
    public void Print()
    {
        if (!CanPrint) return;
        var layout = _current!;
        string range = IsContinuation ? "断打新增记录" : "整单";
        Run("打印", async token =>
        {
            if (!await _confirm($"将通过宿主打印服务提交{range}，共 {layout.Pages.Count} 页。确认打印吗？")) return "已取消打印。";
            token.ThrowIfCancellationRequested();
            var result = await _report.PrintPreviewAsync(layout, token);
            return result.Success ? "打印作业已提交。" : $"打印未提交，{result.Message}";
        });
    }

    /// <summary>在打开系统窗口或进入后台工作之前先登记待完成任务，禁用重复提交。</summary>
    /// <param name="name">界面中显示的操作名称。</param>
    /// <param name="execute">在当前预览上下文串行执行的操作，返回状态文字。</param>
    /// <param name="refreshing">本次是否主动刷新并等待窗口注册表更新。</param>
    private void Run(string name, Func<CancellationToken, Task<string>> execute, bool refreshing = false)
    {
        _busy = true;
        Status = $"正在{name}…";
        PendingOperation = RunAsync(name, execute, refreshing);
        Notify();
    }

    /// <summary>隔离一次交互的取消范围。关闭和新批次替换后，迟到的成功或异常均不覆盖新状态。</summary>
    /// <param name="name">失败时提示的操作。</param>
    /// <param name="execute">使用本次取消令牌的异步操作。</param>
    /// <param name="refreshing">主动刷新仅响应窗口关闭，不被自身的替换回调取消。</param>
    /// <returns>窗口关闭时等待的后台工作。</returns>
    private async Task RunAsync(string name, Func<CancellationToken, Task<string>> execute, bool refreshing)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        if (!refreshing) _operation = cancellation;
        try
        {
            await Task.Yield();
            cancellation.Token.ThrowIfCancellationRequested();
            string message = await execute(cancellation.Token);
            if (!cancellation.IsCancellationRequested) Status = message;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested) Status = $"{name}失败，{error.Message}";
        }
        finally
        {
            _operation = null;
            _busy = false;
            Notify();
        }
    }

    /// <summary>后台逐页生成图像，提交前确认整单来源和窗口版本。失败、取消或过期时回收所有候选位图。</summary>
    /// <param name="layout">要显示的完整或断打布局。</param>
    /// <param name="settings">断打定位，普通布局为空。</param>
    /// <param name="index">期望选中的物理页下标，超出范围时取最近一页。</param>
    /// <param name="token">窗口、刷新或本次交互的取消令牌。</param>
    /// <returns>位图切换或清理完成的任务。</returns>
    private async Task DisplayAsync(ReportLayoutDocument layout, PrintContinuation? settings, int index, CancellationToken token)
    {
        int version = _version;
        var full = settings is null ? layout : _full;
        List<PreviewPage> pages = [];
        try
        {
            for (int i = 0; i < layout.Pages.Count; i++)
            {
                int pageIndex = i;
                var data = await Task.Run(() => _report.RenderPageAsync(layout, pageIndex, token), token);
                token.ThrowIfCancellationRequested();
                if (_closed || version != _version) return;
                using MemoryStream stream = new(data);
                pages.Add(new($"第 {i + 1} 页", new Bitmap(stream)));
            }
            token.ThrowIfCancellationRequested();
            if (_closed || version != _version) return;
            if (!ReferenceEquals(_report.PreparedPages, full))
                throw new InvalidOperationException("整单已变更，请重新取数并刷新。");
            Clear();
            _full = full;
            _current = layout;
            _active = settings;
            Pages = pages;
            _selected = pages.Count == 0 ? null : pages[Math.Clamp(index, 0, pages.Count - 1)];
            pages = [];
        }
        finally { foreach (var page in pages) page.Image.Dispose(); }
    }

    /// <summary>释放上一批位图，同时清除所有可提交的布局引用和断打设置。</summary>
    private void Clear()
    {
        _full = _current = null;
        Draft = null;
        _active = null;
        _selected = null;
        foreach (var page in Pages) page.Image.Dispose();
        Pages = [];
    }

    /// <summary>批量更新页面、提示和命令状态，不向已关闭的视图发送通知。</summary>
    private void Notify()
    {
        if (!_closed) PropertyChanged?.Invoke(this, new(string.Empty));
    }

    /// <summary>窗口关闭时立即取消工作，完成中的任务由宿主等待后再释放令牌源。</summary>
    internal void Close()
    {
        if (_closed) return;
        _closed = true;
        _lifetime.Cancel();
        Clear();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Close();
        _lifetime.Dispose();
    }
}

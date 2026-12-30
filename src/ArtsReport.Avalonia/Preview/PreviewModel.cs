using System.ComponentModel;
using Avalonia.Media.Imaging;
using ArtsReport.Core;
using ArtsReport.Desktop.Runtime.Preview;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using EngineReport = ArtsReport.Integration.Report;

namespace ArtsReport.Avalonia.Preview;

/// <summary>管理一个业务预览窗口。首屏解码后才切换页集，打印与导出只能使用当前已展示的布局。</summary>
internal sealed class PreviewModel : INotifyPropertyChanged, IDisposable
{
    private readonly EngineReport _report;
    private readonly Func<string, Task<string?>> _selectPath;
    private readonly Func<string, Task<bool>> _confirm;
    private readonly Func<PrinterSelection, Task<bool>>? _selectPrinter;
    private readonly CancellationTokenSource _lifetime;
    private CancellationTokenSource? _operation;
    private ReportLayoutDocument? _full, _current;
    private PrintContinuation? _active;
    private readonly PreviewPageCache<Bitmap, PreviewPage> _cache;
    private Task _command = Task.CompletedTask;
    private string _status = "";
    private double _zoomPercent = 100;
    private bool _busy, _loading = true, _closed;
    private int _version;

    private const double MinZoomPercent = 25;
    private const double MaxZoomPercent = 400;
    private static readonly double[] ZoomPresets = [50, 75, 100, 125, 150, 200];

    /// <summary>绑定宿主的报表、文件选择和确认交互。只检查模板是否存在，不查询设备。</summary>
    /// <param name="report">持有整单快照和打印策略的报表。</param>
    /// <param name="selectPath">按扩展名选择本地保存位置，取消时返回空。</param>
    /// <param name="confirm">确认即将提交的打印范围。</param>
    /// <param name="token">外部取消预览的令牌。</param>
    /// <param name="selectPrinter">默认产品窗口的选机确认交互。无此入口也没有注入服务时禁止打印。</param>
    internal PreviewModel(EngineReport report, Func<string, Task<string?>> selectPath, Func<string, Task<bool>> confirm,
        CancellationToken token, Func<PrinterSelection, Task<bool>>? selectPrinter = null)
    {
        _report = report;
        _cache = new(index => new(index), RenderPageAsync);
        _selectPath = selectPath;
        _confirm = confirm;
        _selectPrinter = selectPrinter;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        try { _ = report.Document; HasTemplate = !report.IsLoadPrepared; }
        catch (InvalidOperationException) { HasTemplate = false; }
    }

    /// <summary>当前选中页，整单刷新尽量保持原页码，断打后回到第一张纸。</summary>
    public PreviewPage? SelectedPage
    {
        get => _cache.Selected;
        set
        {
            if (value is null || value == _cache.Selected || !CanNavigate) return;
            _cache.Navigate(value, _lifetime.Token, Notify);
            Notify();
        }
    }

    /// <summary>当前选中物理页的从零开始下标；无页面时返回 -1。</summary>
    public int CurrentPageIndex => SelectedPage?.Index ?? -1;

    /// <summary>工具栏页码下拉框旁的总页数说明文字。</summary>
    public string PageCounterText => Pages.Count == 0 ? "0 / 0 页" : $"共 {Pages.Count} 页";

    /// <summary>底部状态栏显示的当前页码与总页数。</summary>
    public string FooterPageText => Pages.Count == 0 ? "无页面" : $"第 {Math.Max(1, CurrentPageIndex + 1)} / {Pages.Count} 页";

    /// <summary>是否允许切换到上一页。</summary>
    public bool CanPreviousPage => CanNavigate && CurrentPageIndex > 0;

    /// <summary>是否允许切换到下一页。</summary>
    public bool CanNextPage => CanNavigate && CurrentPageIndex >= 0 && CurrentPageIndex < Pages.Count - 1;

    /// <summary>当前预览缩放百分比，自动限制在 25% 至 400% 之间。</summary>
    public double ZoomPercent
    {
        get => _zoomPercent;
        set => SetZoomPercent(value);
    }

    /// <summary>当前缩放倍率系数。</summary>
    public double ZoomScale => _zoomPercent / 100.0;

    /// <summary>当前缩放百分比的显示文本。</summary>
    public string ZoomText => $"{_zoomPercent:0}%";

    /// <summary>按当前缩放倍率计算后的页面显示宽度（像素）。</summary>
    public double ScaledPageWidth => (SelectedPage?.Image?.Size.Width ?? 0) * ZoomScale;

    /// <summary>按当前缩放倍率计算后的页面显示高度（像素）。</summary>
    public double ScaledPageHeight => (SelectedPage?.Image?.Size.Height ?? 0) * ZoomScale;

    /// <summary>是否允许继续放大。</summary>
    public bool CanZoomIn => !_closed && _zoomPercent < MaxZoomPercent;

    /// <summary>是否允许继续缩小。</summary>
    public bool CanZoomOut => !_closed && _zoomPercent > MinZoomPercent;

    /// <summary>是否可一键恢复到 100% 原始尺寸。</summary>
    public bool CanResetZoom => !_closed && Math.Abs(_zoomPercent - 100) > 0.01;

    /// <summary>只包含同一批次完整生成的页面，刷新失败时为空。</summary>
    public IReadOnlyList<PreviewPage> Pages => _cache.Pages;

    /// <summary>每个窗口独立的导出选项，不随报表模板保存。</summary>
    public PreviewExportOptions ExportSettings { get; } = new();

    /// <summary>复用产品导出器提供的格式集合，由视图绑定下拉选择。</summary>
    public IReadOnlyList<RenderFormat> Formats => PreviewExportOptions.Formats;

    /// <summary>上一次命令真实结束时完成的任务，用于延迟释放报表。</summary>
    internal Task PendingOperation => Task.WhenAll(_command, _cache.Pending);

    /// <summary>只在编辑断打设置时存在。暂存值不影响当前已确认的布局。</summary>
    public ContinuationDraft? Draft { get; private set; }

    /// <summary>窗口是否持有原始业务模板。历史准备文件不能单独用于重新取数。</summary>
    public bool HasTemplate { get; }

    /// <summary>宿主明确提供服务或产品窗口具备选机确认入口时允许发起交互，不在显示预览时探测设备。</summary>
    public bool HasPrinter => _report.HasPreviewPrinter || _selectPrinter is not null;

    /// <summary>没有打印策略时直接说明原因，断打时突出已缩小的输出范围。</summary>
    public string PrintCaption => !HasPrinter ? "打印服务未启用" : IsContinuation ? "打印新增…" : "打印…";

    /// <summary>窗口未关闭且无交互或页面替换正在进行时允许下一步操作。</summary>
    public bool Ready => !_closed && !_busy && !_loading && !_cache.Loading && !_lifetime.IsCancellationRequested;

    /// <summary>等待单页解码时仍允许跳转到其他页。</summary>
    public bool CanNavigate => !_closed && !_busy && !_loading && !_lifetime.IsCancellationRequested && HasCurrentPages;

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
    public string Status
    {
        get => _cache.Error ?? _status;
        private set { _cache.DismissError(); _status = value; }
    }

    /// <summary>等待首屏或整批更新时显示进度与关闭入口，避免用户面对空白画布。</summary>
    public bool IsPreparing => !_closed && _loading;

    /// <summary>底部状态栏展示当前操作进度，无页面时明确区别等待中与空报表。</summary>
    public string DisplayStatus => IsPreparing ? "正在准备预览…" :
        _cache.Loading ? $"正在加载第 {CurrentPageIndex + 1} 页…" :
        string.IsNullOrWhiteSpace(Status)
        ? (Pages.Count > 0 ? "就绪 · Ctrl+滚轮缩放，PageUp/PageDown 翻页" : "当前报表没有可预览的页面。")
        : Status;

    /// <summary>只从完整布局提取首条明细作为定位参考，切换断打方式不重复偏移。</summary>
    private LayoutBand? FirstRow => ContinuationDraft.FindFirstRow(_full);

    /// <summary>文件选择、打印确认和异步重排返回后重新验证原整单仍为当前批次。</summary>
    private bool HasCurrentPages => !_closed && Pages.Count > 0 && _current is not null && ReferenceEquals(_full, _report.PreparedPages);

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>首次显示与外部刷新共用。先使旧布局失效，再准备新页面，任何失败都不恢复旧批次输出。</summary>
    /// <param name="layout">宿主最新整单的完整布局。</param>
    /// <param name="token">取消页面生成的会话令牌。</param>
    /// <returns>目标页已完成解码或取消的任务。</returns>
    internal async Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        if (_closed) return;
        int index = IsContinuation ? 0 : CurrentPageIndex;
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

    /// <summary>切换到上一页。</summary>
    public void PreviousPage()
    {
        if (CanPreviousPage) SelectedPage = Pages[CurrentPageIndex - 1];
    }

    /// <summary>切换到下一页。</summary>
    public void NextPage()
    {
        if (CanNextPage) SelectedPage = Pages[CurrentPageIndex + 1];
    }

    /// <summary>按预设档位放大预览比例。</summary>
    public void ZoomIn()
    {
        if (CanZoomIn) SetZoomPercent(NextZoomStep(1));
    }

    /// <summary>按预设档位缩小预览比例。</summary>
    public void ZoomOut()
    {
        if (CanZoomOut) SetZoomPercent(NextZoomStep(-1));
    }

    /// <summary>重置预览比例为 100%。</summary>
    public void ResetZoom() => SetZoomPercent(100);

    /// <summary>在合法范围内更新缩放百分比并刷新页面尺寸与工具栏状态。</summary>
    /// <param name="value">目标缩放百分比（25 至 400）。</param>
    internal void SetZoomPercent(double value)
    {
        if (!double.IsFinite(value)) return;
        double clamped = Math.Clamp(Math.Round(value), MinZoomPercent, MaxZoomPercent);
        if (Math.Abs(_zoomPercent - clamped) < 0.01) return;
        _zoomPercent = clamped;
        PropertyChanged?.Invoke(this, new(nameof(ZoomPercent)));
        PropertyChanged?.Invoke(this, new(nameof(ZoomScale)));
        PropertyChanged?.Invoke(this, new(nameof(ZoomText)));
        PropertyChanged?.Invoke(this, new(nameof(ScaledPageWidth)));
        PropertyChanged?.Invoke(this, new(nameof(ScaledPageHeight)));
        PropertyChanged?.Invoke(this, new(nameof(CanZoomIn)));
        PropertyChanged?.Invoke(this, new(nameof(CanZoomOut)));
        PropertyChanged?.Invoke(this, new(nameof(CanResetZoom)));
    }

    /// <summary>计算下一次放大或缩小的目标百分比；超出预设范围时按 15% 步进。</summary>
    /// <param name="direction">正数表示放大，负数表示缩小。</param>
    /// <returns>目标缩放百分比。</returns>
    private double NextZoomStep(int direction)
    {
        if (direction > 0)
        {
            foreach (double preset in ZoomPresets)
            {
                if (preset > _zoomPercent + 0.5) return preset;
            }
            return _zoomPercent + 15;
        }

        for (int i = ZoomPresets.Length - 1; i >= 0; i--)
        {
            if (ZoomPresets[i] < _zoomPercent - 0.5) return ZoomPresets[i];
        }
        return _zoomPercent - 15;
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

    /// <summary>从当前业务模板重排，只有新布局首屏完成才允许后续打印与导出。</summary>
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

    /// <summary>按窗口实际持有的整单或断打页面确认打印，并保留后端的目标、份数和部分提交回执。</summary>
    public void Print()
    {
        if (!CanPrint) return;
        var layout = _current!;
        Run("打印", async token =>
        {
            var result = await _report.ConfirmPreviewPrintAsync(layout, _confirm, SelectPrinterAsync, token);
            if (result is null) return "已取消打印。";
            return result.Success ? result.Message : $"打印未全部完成，{result.Message}";
        });
    }

    /// <summary>仅在未注入打印服务并已明确点击打印时查询系统队列。关闭或刷新后不弹出迟到的对话框。</summary>
    /// <param name="scope">本次要输出的范围和页数。</param>
    /// <param name="preferred">准备时冻结的目标，失效时等待用户重新选择。</param>
    /// <param name="token">本次预览操作的取消令牌。</param>
    /// <returns>明确确认的队列与份数，取消时返回空。</returns>
    private async Task<PrintOptions?> SelectPrinterAsync(string scope, string? preferred, CancellationToken token)
    {
        if (_selectPrinter is null) throw new InvalidOperationException("当前窗口不支持选择打印机。");
        var printers = await _report.GetPrintersAsync(token);
        token.ThrowIfCancellationRequested();
        var selection = new PrinterSelection(scope, printers, preferred);
        if (!await _selectPrinter(selection)) return null;
        token.ThrowIfCancellationRequested();
        return selection.Read();
    }

    /// <summary>在打开系统窗口或进入后台工作之前先登记待完成任务，禁用重复提交。</summary>
    /// <param name="name">界面中显示的操作名称。</param>
    /// <param name="execute">在当前预览上下文串行执行的操作，返回状态文字。</param>
    /// <param name="refreshing">本次是否主动刷新并等待窗口注册表更新。</param>
    private void Run(string name, Func<CancellationToken, Task<string>> execute, bool refreshing = false)
    {
        _busy = true;
        Status = $"正在{name}…";
        _command = RunAsync(name, execute, refreshing);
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

    /// <summary>按单个物理页渲染，不引入连续图片输出的页间空白。</summary>
    /// <param name="layout">当前窗口的整单或断打布局。</param>
    /// <param name="index">从零开始的物理页下标。</param>
    /// <param name="token">取消当前解码的令牌。</param>
    /// <returns>已脱离源流的预览位图。</returns>
    private async Task<Bitmap> RenderPageAsync(ReportLayoutDocument layout, int index, CancellationToken token)
    {
        var data = await Task.Run(() => _report.RenderPageAsync(layout, index, token), token);
        token.ThrowIfCancellationRequested();
        using MemoryStream stream = new(data);
        return new Bitmap(stream);
    }

    /// <summary>首屏生成后再次核对准备批次，原子替换布局和页码，保留整单导出及打印范围。</summary>
    /// <param name="layout">目标整单或断打布局。</param>
    /// <param name="settings">要应用的断打设置，整单为空。</param>
    /// <param name="index">期望显示的页码下标。</param>
    /// <param name="token">替换操作的取消令牌。</param>
    /// <returns>目标布局是否已经发布。</returns>
    private async Task<bool> DisplayAsync(ReportLayoutDocument layout, PrintContinuation? settings, int index, CancellationToken token)
    {
        int version = _version;
        var full = settings is null ? layout : _full;
        bool IsCurrent()
        {
            if (_closed || version != _version) return false;
            if (!ReferenceEquals(_report.PreparedPages, full))
                throw new InvalidOperationException("整单已变更，请重新取数并刷新。");
            return true;
        }

        if (!await _cache.ReplaceAsync(layout, index, IsCurrent, token)) return false;
        _full = full;
        _current = layout;
        _active = settings;
        Draft = null;
        return true;
    }

    /// <summary>释放上一批位图，同时清除所有可提交的布局引用和断打设置。</summary>
    private void Clear()
    {
        _full = _current = null;
        Draft = null;
        _active = null;
        _cache.Clear();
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

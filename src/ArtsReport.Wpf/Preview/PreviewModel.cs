using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastReport.Export.Image;
using ArtsReport.Core;
using ArtsReport.Desktop.Runtime.Preview;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using EngineReport = ArtsReport.Integration.Report;

namespace ArtsReport.Wpf.Preview;

/// <summary>单窗口持有整单和当前显示布局。打印与导出只使用已展示的布局，断打取消或失败不更改原准备页。</summary>
internal sealed class PreviewModel : INotifyPropertyChanged, IDisposable
{
    private readonly EngineReport _report;
    private readonly Func<ReportLayoutDocument, Task<bool>>? _print;
    private readonly string _printCaption;
    private readonly CancellationTokenSource _lifetime;
    private CancellationTokenSource? _batchOperation;
    private ReportLayoutDocument? _full;
    private PrintContinuation? _active;
    private readonly PreviewPageCache<ImageSource, PreviewPage> _cache = new(index => new(index), RenderPageAsync);
    private Task _command = Task.CompletedTask;
    private string _status = "";
    private double _zoomPercent = 100;
    private bool _busy, _loading = true, _closed;
    private int _version;

    /// <summary>绑定一次预览的交互策略。历史快照缺少业务模板时仅显示准备页，不发起重排。</summary>
    /// <param name="report">拥有原始准备页和数据的报表。</param>
    /// <param name="print">Windows 或旧宿主的打印入口。留空时仅允许经确认使用宿主显式注入的服务。</param>
    /// <param name="caption">普通打印按钮的本地化标题。</param>
    /// <param name="token">窗口的外部取消令牌。</param>
    internal PreviewModel(EngineReport report, Func<ReportLayoutDocument, Task<bool>>? print, string caption, CancellationToken token)
    {
        _report = report;
        _print = print;
        _printCaption = caption;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        try { _ = report.Document; CanRefresh = true; }
        catch (InvalidOperationException) { CanRefresh = false; }
        PrintCommand = new(() => CanPrint && CanSelectLayout, () => Run("打印", PrintAsync));
        ExportCommand = new(() => CanExport, () => Run("导出", ExportAsync));
        RefreshCommand = new(() => CanRefresh && Ready && !IsEditing, () => Run("刷新", RefreshAsync));
        EditCommand = new(() => CanContinue && CanSelectLayout, BeginEdit);
        ApplyCommand = new(() => Ready && IsEditing && HasPages, () => Run("断打预览", ApplyAsync));
        CancelCommand = new(() => !_closed && IsEditing, CancelEdit);
        RestoreCommand = new(() => IsContinuation && CanSelectLayout, () => Run("恢复整单", RestoreAsync));
        FirstPageCommand = new(() => CanNavigate && CurrentPageIndex > 0, () => GoToPage(0));
        PreviousPageCommand = new(() => CanNavigate && CurrentPageIndex > 0, () => GoToPage(CurrentPageIndex - 1));
        NextPageCommand = new(() => CanNavigate && CurrentPageIndex >= 0 && CurrentPageIndex < Pages.Count - 1, () => GoToPage(CurrentPageIndex + 1));
        LastPageCommand = new(() => CanNavigate && CurrentPageIndex >= 0 && CurrentPageIndex < Pages.Count - 1, () => GoToPage(Pages.Count - 1));
        ZoomInCommand = new(() => !_closed && ZoomPercent < MaxZoomPercent, () => SetZoomPercent(NextZoomStep(1)));
        ZoomOutCommand = new(() => !_closed && ZoomPercent > MinZoomPercent, () => SetZoomPercent(NextZoomStep(-1)));
        ResetZoomCommand = new(() => !_closed && Math.Abs(ZoomPercent - 100) > 0.01, () => SetZoomPercent(100));
    }

    private const double MinZoomPercent = 25;
    private const double MaxZoomPercent = 400;

    /// <summary>当前预览页，内容始终与当前布局对应。</summary>
    public IReadOnlyList<PreviewPage> Pages => _cache.Pages;

    /// <summary>当前选中的物理页。重排后回到第一页以便检查纸面起点。</summary>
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

    /// <summary>当前布局的总页数。</summary>
    public int PageCount => Pages.Count;

    /// <summary>工具栏页码下拉框旁的总页数说明文字。</summary>
    public string PageCounterText => Pages.Count == 0 ? "0 / 0 页" : $"共 {Pages.Count} 页";

    /// <summary>底部状态栏显示的当前页码与总页数。</summary>
    public string FooterPageText => Pages.Count == 0 ? "无页面" : $"第 {Math.Max(1, CurrentPageIndex + 1)} / {Pages.Count} 页";

    /// <summary>工具栏支持的常用缩放百分比档位。</summary>
    public IReadOnlyList<double> ZoomPresets { get; } = [50, 75, 100, 125, 150, 200];

    /// <summary>当前预览缩放百分比，自动限制在 25% 至 400% 之间。</summary>
    public double ZoomPercent
    {
        get => _zoomPercent;
        set => SetZoomPercent(value);
    }

    /// <summary>用于纸张图像布局缩放的倍率系数。</summary>
    public double ZoomScale => _zoomPercent / 100.0;

    /// <summary>当前缩放百分比的显示文本。</summary>
    public string ZoomText => $"{_zoomPercent:0}%";

    /// <summary>窗口关闭时需要等待的最后一项交互工作。</summary>
    internal Task PendingOperation => Task.WhenAll(_command, _cache.Pending);

    /// <summary>图像已准备好的当前布局，打印只能使用此实例，零页和未完成刷新时不可提交。</summary>
    internal ReportLayoutDocument? CurrentLayout { get; private set; }

    /// <summary>由原生窗口按扩展名选择输出文件，返回空值表示取消。未接入时禁用导出。</summary>
    internal Func<string, string?>? SelectExportPath { private get; set; }

    /// <summary>宿主提供打印服务时，由窗口展示本次作业范围并取得确认。未接入时禁止直接提交。</summary>
    internal Func<string, bool>? ConfirmHostPrint { private get; set; }

    /// <summary>当前窗口独有的格式和工作表设置，不写入报表、准备页或其它预览窗口。</summary>
    public PreviewExportOptions ExportSettings { get; } = new();

    /// <summary>与其他桌面端共用的可导出格式，顺序与共享格式清单一致。</summary>
    public IReadOnlyList<RenderFormat> ExportFormats => PreviewExportOptions.Formats;

    /// <summary>已显示当前批次，且未编辑断打参数时，才允许设置导出格式和选择目标文件。</summary>
    public bool CanExport => SelectExportPath is not null && CanSelectLayout;

    /// <summary>未提交的定位草稿。取消、刷新、关闭或成功应用后清空。</summary>
    public ContinuationDraft? Draft { get; private set; }

    /// <summary>是否有可编辑的模板，准备文件不能单独作为数据源。</summary>
    public bool CanRefresh { get; }

    /// <summary>只有可重新取数的模板允许断打。核对新增内容和导出均不需要打印权限。</summary>
    public bool CanContinue => CanRefresh && !_report.IsLoadPrepared && ContinuationDraft.FindFirstRow(_full) is not null;

    /// <summary>宿主是否提供当前布局的打印入口。</summary>
    public bool CanPrint => _print is not null || (_report.HasPreviewPrinter && ConfirmHostPrint is not null);

    /// <summary>是否在编辑纸面参数。编辑期间禁止打印旧页。</summary>
    public bool IsEditing => Draft is not null;

    /// <summary>是否正在显示仅包含新增记录的布局。</summary>
    public bool IsContinuation => _active is not null;

    /// <summary>是否允许发起新操作或修改输入，取消当前重排始终单独可用。</summary>
    public bool Ready => !_closed && !_busy && !_loading && !_cache.Loading && !_lifetime.IsCancellationRequested;

    /// <summary>防止外部更新报表后在旧窗口中提交过期布局。</summary>
    private bool HasPages => Pages.Count > 0 && ReferenceEquals(_report.PreparedPages, _full);

    /// <summary>仅允许从稳定的已展示页面启动重排或打印。</summary>
    private bool CanSelectLayout => Ready && !IsEditing && HasPages;

    /// <summary>允许在当前有效的已渲染页集中切换物理页。</summary>
    public bool CanNavigate => !_closed && !_busy && !_loading && !_lifetime.IsCancellationRequested && HasPages;

    /// <summary>断打模式明确提示只提交新增内容。</summary>
    public string PrintCaption => IsContinuation ? "打印新增" : _printCaption;

    /// <summary>当前已经生效的起始位置及过滤条数，不随编辑框的试填内容改变。</summary>
    public string Summary => _active is not { } settings ? "" :
        $"断打预览　已跳过 {settings.SkipRows} 条　" +
        (settings.StartRow is int row ? $"纸面第 {row} 行　" : "") +
        $"起点距纸顶 {settings.GetStartMillimeters():0.###} 毫米";

    /// <summary>当前操作状态或可供修正的错误提示。</summary>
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

    /// <summary>仅提交当前已预览的整单或断打结果。</summary>
    public PreviewCommand PrintCommand { get; }

    /// <summary>选择本地文件并导出当前完整布局，断打模式只导出新增记录。</summary>
    public PreviewCommand ExportCommand { get; }

    /// <summary>重新取数并以新整单替换当前内容。</summary>
    public PreviewCommand RefreshCommand { get; }

    /// <summary>开始编辑独立的断打参数。</summary>
    public PreviewCommand EditCommand { get; }

    /// <summary>校验并重排，成功后方可打印。</summary>
    public PreviewCommand ApplyCommand { get; }

    /// <summary>丢弃草稿并取消进行中的重排。</summary>
    public PreviewCommand CancelCommand { get; }

    /// <summary>使用原始准备页恢复整单，不重新取数。</summary>
    public PreviewCommand RestoreCommand { get; }

    /// <summary>跳转到第一页。</summary>
    public PreviewCommand FirstPageCommand { get; }

    /// <summary>跳转到上一页。</summary>
    public PreviewCommand PreviousPageCommand { get; }

    /// <summary>跳转到下一页。</summary>
    public PreviewCommand NextPageCommand { get; }

    /// <summary>跳转到最后一页。</summary>
    public PreviewCommand LastPageCommand { get; }

    /// <summary>放大当前预览比例。</summary>
    public PreviewCommand ZoomInCommand { get; }

    /// <summary>缩小当前预览比例。</summary>
    public PreviewCommand ZoomOutCommand { get; }

    /// <summary>将预览比例重置为 100%。</summary>
    public PreviewCommand ResetZoomCommand { get; }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>首次显示及宿主刷新共用的整单替换。刷新开始即撤销断打，失败不允许继续打印旧页。</summary>
    /// <param name="layout">本轮正式准备的整单布局。</param>
    /// <param name="token">准备或外部预览会话令牌。</param>
    /// <returns>目标页已完成解码或取消的任务。</returns>
    internal async Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        if (_closed) return;
        int index = IsContinuation ? 0 : CurrentPageIndex;
        int generation = ++_version;
        _loading = true;
        _batchOperation?.Cancel();
        ClearPages();
        Notify();
        try
        {
            if (!await DisplayAsync(layout, null, index, token)) return;
            Status = CanRefresh ? "" : "历史预处理快照未加载业务模板，不能重新取数。";
        }
        finally
        {
            if (generation == _version) { _loading = false; Notify(); }
        }
    }

    /// <summary>取当前整单的数据带作输入参考，默认不推断已印条数和纸面行号。</summary>
    private void BeginEdit()
    {
        Draft = new(_active, ContinuationDraft.FindFirstRow(_full));
        Status = "";
        Notify();
    }

    /// <summary>撤销未提交的编辑，保留最后一次成功的预览和打印对应关系。</summary>
    private void CancelEdit()
    {
        Draft = null;
        _batchOperation?.Cancel();
        Status = "已取消设置，预览未变。";
        Notify();
    }

    /// <summary>启动串行命令，先登记待完成任务，再进入可能有嵌套消息循环的系统打印对话框。</summary>
    /// <param name="name">错误时提示的操作名。</param>
    /// <param name="action">一次操作，异常由当前窗口呈现。</param>
    private void Run(string name, Func<Task> action)
    {
        _busy = true;
        Status = $"正在{name}…";
        _command = RunAsync(name, action);
        Notify();
    }

    /// <summary>恢复命令可用性前等待实际任务结束，不允许取消后再提交迟到结果。</summary>
    /// <param name="name">操作名称。</param>
    /// <param name="action">在当前窗口上下文执行的操作。</param>
    /// <returns>窗口关闭时可等待的任务。</returns>
    private async Task RunAsync(string name, Func<Task> action)
    {
        int generation = _version;
        try
        {
            await Task.Yield();
            if (generation == _version && !_lifetime.IsCancellationRequested) await action();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested || generation != _version || !IsEditing)
        {
            if (!_closed && generation == _version) Status = $"已取消{name}。";
        }
        catch (Exception error)
        {
            if (!_closed && generation == _version) Status = $"{name}失败，{error.Message}";
        }
        finally
        {
            _busy = false;
            Notify();
        }
    }

    /// <summary>以输入快照重新分页。确认前不清空旧布局，失败后保留草稿供修正，不自动启用打印。</summary>
    /// <returns>新布局和首屏图像均已就绪，或因取消和失败退出。</returns>
    private async Task ApplyAsync()
    {
        if (Draft is not { } draft) return;
        var settings = draft.Read();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _batchOperation = cancellation;
        try
        {
            var token = cancellation.Token;
            var layout = await Task.Run(() => _report.PrepareContinuationAsync(settings, token), token);
            token.ThrowIfCancellationRequested();
            if (layout.Pages.Count == 0) throw new InvalidOperationException("没有可断打的新增记录。");
            if (!await DisplayAsync(layout, settings, 0, token)) return;
            Status = "请核对纸面起点。当前仅包含新增记录。";
        }
        finally { _batchOperation = null; }
    }

    /// <summary>重新绘制原始整单，避免在 32 位宿主长期同时缓存两份页面位图。</summary>
    /// <returns>原整单重新成为当前预览的任务。</returns>
    private async Task RestoreAsync()
    {
        var layout = _full!;
        if (!await DisplayAsync(layout, null, 0, _lifetime.Token)) return;
        Status = "已恢复整单。";
    }

    /// <summary>刷新通过窗口注册表回调替换全部页面，准备失败时清除已失效的页面。</summary>
    /// <returns>等待本次取数与所有窗口刷新。</returns>
    private async Task RefreshAsync()
    {
        try
        {
            await _report.RefreshAsync(_lifetime.Token);
            Status = _report.NeedRefresh ? "已更新，仍有后续刷新请求。" : "刷新完成，已显示整单。";
        }
        catch
        {
            ClearPages();
            throw;
        }
    }

    /// <summary>从当前已呈现的整单或断打布局取得输出快照。确认返回后由窗口版本及共享输出入口再次核对批次。</summary>
    /// <returns>仍对应当前准备批次的有效布局。</returns>
    /// <exception cref="InvalidOperationException">外部报表已更换准备页，或当前没有有效页面。</exception>
    private ReportLayoutDocument RequireCurrentLayout() =>
        HasPages && CurrentLayout is { } layout ? layout : throw new InvalidOperationException("当前预览已过期，请先刷新。");

    /// <summary>选址后导出当前布局，在外部刷新或关闭时请求取消。取消选址不生成文件。</summary>
    /// <returns>本次文件写入完成或用户取消的任务。</returns>
    private async Task ExportAsync()
    {
        int generation = _version;
        var layout = RequireCurrentLayout();
        string? path = SelectExportPath!(ExportSettings.Extension);
        if (generation != _version) return;
        if (string.IsNullOrWhiteSpace(path))
        {
            Status = "已取消导出。";
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _batchOperation = cancellation;
        try
        {
            await ExportSettings.ExportAsync(_report, layout, path, cancellation.Token);
            if (generation == _version) Status = $"已导出至 {path}";
        }
        finally { _batchOperation = null; }
    }

    /// <summary>默认入口沿用 Windows 对话框。注入服务须先取得原生确认，拒绝提交时不改走系统队列。</summary>
    /// <returns>系统提交完成或用户取消的任务。</returns>
    private async Task PrintAsync()
    {
        int generation = _version;
        var layout = RequireCurrentLayout();
        if (_print is not null)
        {
            bool submitted = await _print(layout);
            if (generation == _version) Status = submitted ? "打印作业已提交。" : "已取消打印。";
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _batchOperation = cancellation;
        try
        {
            var receipt = await _report.ConfirmPreviewPrintAsync(layout,
                prompt => Task.FromResult(ConfirmHostPrint?.Invoke(prompt) == true),
                static (_, _, _) => Task.FromResult<PrintOptions?>(null), cancellation.Token);
            if (generation != _version) return;
            Status = receipt is null ? "已取消打印。"
                : receipt.Success ? receipt.Message : $"打印未全部完成，{receipt.Message}";
        }
        finally { _batchOperation = null; }
    }

    /// <summary>按单个物理页渲染，不引入连续图片输出的页间空白。</summary>
    /// <param name="layout">当前窗口的整单或断打布局。</param>
    /// <param name="index">从零开始的物理页下标。</param>
    /// <param name="token">取消当前解码的令牌。</param>
    /// <returns>已脱离源流的预览位图。</returns>
    private static async Task<ImageSource> RenderPageAsync(ReportLayoutDocument layout, int index, CancellationToken token)
    {
        var options = new PngPageOptions { Resolution = (int)LayoutUnitConverter.DefaultDpi };
        var page = layout.Pages[index];
        var data = await Task.Run(() => ImageExport.RenderPageAsync(page, options, RenderPurpose.Preview, token), token);
        token.ThrowIfCancellationRequested();
        using MemoryStream stream = new(data.Content);
        BitmapImage image = new();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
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
        CurrentLayout = layout;
        _active = settings;
        Draft = null;
        return true;
    }

    /// <summary>清除显示页、整单引用和所有断打参数，阻止使用旧批次。</summary>
    private void ClearPages()
    {
        _full = CurrentLayout = null;
        _active = null;
        Draft = null;
        _cache.Clear();
    }

    /// <summary>在合法范围内调整预览缩放百分比并通知界面刷新。</summary>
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
        InvalidateZoomCommands();
    }

    /// <summary>按预设档位计算下一次放大或缩小的目标百分比；超出预设范围时按 15% 步进。</summary>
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

        for (int i = ZoomPresets.Count - 1; i >= 0; i--)
        {
            if (ZoomPresets[i] < _zoomPercent - 0.5) return ZoomPresets[i];
        }
        return _zoomPercent - 15;
    }

    /// <summary>安全跳转到指定物理页下标。</summary>
    /// <param name="index">目标从零开始的页码下标。</param>
    private void GoToPage(int index)
    {
        if (Pages.Count == 0) return;
        SelectedPage = Pages[Math.Clamp(index, 0, Pages.Count - 1)];
    }

    /// <summary>刷新翻页按钮可执行状态。</summary>
    private void InvalidateNavigationCommands()
    {
        FirstPageCommand.Invalidate();
        PreviousPageCommand.Invalidate();
        NextPageCommand.Invalidate();
        LastPageCommand.Invalidate();
    }

    /// <summary>刷新缩放按钮可执行状态。</summary>
    private void InvalidateZoomCommands()
    {
        ZoomInCommand.Invalidate();
        ZoomOutCommand.Invalidate();
        ResetZoomCommand.Invalidate();
    }

    /// <summary>在状态整体更新后通知绑定目标和依赖布局的命令。</summary>
    private void Notify()
    {
        if (_closed) return;
        PropertyChanged?.Invoke(this, new(string.Empty));
        PrintCommand.Invalidate();
        ExportCommand.Invalidate();
        RefreshCommand.Invalidate();
        EditCommand.Invalidate();
        ApplyCommand.Invalidate();
        CancelCommand.Invalidate();
        RestoreCommand.Invalidate();
        InvalidateNavigationCommands();
        InvalidateZoomCommands();
    }

    /// <summary>撤销窗口的所有未完成任务并立即释放布局引用，由宿主等待进行中的异步工作。</summary>
    internal void Close()
    {
        if (_closed) return;
        _closed = true;
        _version++;
        _lifetime.Cancel();
        ClearPages();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Close();
        _lifetime.Dispose();
    }
}

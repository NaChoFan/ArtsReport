using System.ComponentModel;
using System.Windows.Media.Imaging;
using FastReport.Export.Image;
using ArtsReport.Core;
using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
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
    private PreviewPage? _selected;
    private bool _busy, _loading, _closed;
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
    }

    /// <summary>当前预览页，内容始终与当前布局对应。</summary>
    public IReadOnlyList<PreviewPage> Pages { get; private set; } = [];

    /// <summary>当前选中的物理页。重排后回到第一页以便检查纸面起点。</summary>
    public PreviewPage? SelectedPage
    {
        get => _selected;
        set
        {
            if (_selected == value || value is null && Pages.Count > 0) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new(nameof(SelectedPage)));
        }
    }

    /// <summary>窗口关闭时需要等待的最后一项交互工作。</summary>
    internal Task PendingOperation { get; private set; } = Task.CompletedTask;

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
    public bool Ready => !_closed && !_busy && !_loading && !_lifetime.IsCancellationRequested;

    /// <summary>防止外部更新报表后在旧窗口中提交过期布局。</summary>
    private bool HasPages => Pages.Count > 0 && ReferenceEquals(_report.PreparedPages, _full);

    /// <summary>仅允许从稳定的已展示页面启动重排或打印。</summary>
    private bool CanSelectLayout => Ready && !IsEditing && HasPages;

    /// <summary>断打模式明确提示只提交新增内容。</summary>
    public string PrintCaption => IsContinuation ? "打印新增" : _printCaption;

    /// <summary>当前已经生效的起始位置及过滤条数，不随编辑框的试填内容改变。</summary>
    public string Summary => _active is not { } settings ? "" :
        $"断打预览　已跳过 {settings.SkipRows} 条　" +
        (settings.StartRow is int row ? $"纸面第 {row} 行　" : "") +
        $"起点距纸顶 {settings.GetStartMillimeters():0.###} 毫米";

    /// <summary>当前操作状态或可供修正的错误提示。</summary>
    public string Status { get; private set; } = "";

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

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>首次显示及宿主刷新共用的整单替换。刷新开始即撤销断打，失败不允许继续打印旧页。</summary>
    /// <param name="layout">本轮正式准备的整单布局。</param>
    /// <param name="token">准备或外部预览会话令牌。</param>
    /// <returns>完成所有页面解码的任务。</returns>
    internal async Task ReplaceAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        if (_closed) return;
        int index = IsContinuation ? 0 : Pages.ToList().IndexOf(SelectedPage!);
        int generation = ++_version;
        _loading = true;
        _batchOperation?.Cancel();
        ClearPages();
        Notify();
        try
        {
            var pages = await RenderAsync(layout, token);
            token.ThrowIfCancellationRequested();
            if (generation != _version || _closed) return;
            _full = layout;
            Publish(layout, pages, null, index);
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
        PendingOperation = RunAsync(name, action);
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
    /// <returns>新布局和全部图像均已就绪，或因取消和失败退出。</returns>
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
            var pages = await RenderAsync(layout, token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_full, _report.PreparedPages))
                throw new InvalidOperationException("整单已变更，请重新取数并刷新。");
            Publish(layout, pages, settings, 0);
            Status = "请核对纸面起点。当前仅包含新增记录。";
        }
        finally { _batchOperation = null; }
    }

    /// <summary>重新绘制原始整单，避免在 32 位宿主长期同时缓存两份页面位图。</summary>
    /// <returns>原整单重新成为当前预览的任务。</returns>
    private async Task RestoreAsync()
    {
        var layout = _full!;
        var pages = await RenderAsync(layout, _lifetime.Token);
        if (_closed || !ReferenceEquals(_full, layout)) return;
        Publish(layout, pages, null, 0);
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
        var layout = RequireCurrentLayout();
        if (_print is not null)
        {
            Status = await _print(layout) ? "打印作业已提交。" : "已取消打印。";
            return;
        }

        int generation = _version;
        string range = IsContinuation ? "断打新增记录" : "整单";
        bool confirmed = _report.HasPreviewPrinter &&
            ConfirmHostPrint?.Invoke($"将通过宿主打印服务提交{range}，共 {Pages.Count} 页。确认打印吗？") == true;
        if (generation != _version) return;
        if (!confirmed)
        {
            Status = "已取消打印。";
            return;
        }

        var receipt = await _report.PrintPreviewAsync(layout, _lifetime.Token);
        if (generation == _version) Status = receipt.Success ? "打印作业已提交。" : $"打印未提交，{receipt.Message}";
    }

    /// <summary>以指定布局逐页生成预览图。每页渲染允许取消，位图与页面数据一起提交。</summary>
    /// <param name="layout">当前候选布局。</param>
    /// <param name="token">中断准备或切换操作的令牌。</param>
    /// <returns>已脱离源流并冻结的预览图。</returns>
    private static async Task<List<PreviewPage>> RenderAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        List<PreviewPage> pages = [];
        // 连续图片输出末尾附有展示间隔。单页预览须使用独立纸面，避免间隔参与定位和缩放。
        var options = new PngPageOptions { Resolution = (int)LayoutUnitConverter.DefaultDpi };
        for (int index = 0; index < layout.Pages.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var page = layout.Pages[index];
            var imageData = await Task.Run(() => ImageExport.RenderPageAsync(page, options, RenderPurpose.Preview, token), token);
            token.ThrowIfCancellationRequested();
            using MemoryStream stream = new(imageData.Content);
            BitmapImage image = new();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            pages.Add(new($"第 {index + 1} 页", image));
        }
        return pages;
    }

    /// <summary>整体切换布局、模式和图像，外层命令完成后再统一通知视图。</summary>
    /// <param name="layout">已完成预览的布局。</param>
    /// <param name="pages">该布局对应的全部位图。</param>
    /// <param name="settings">本次确认的断打设置，空值表示整单。</param>
    /// <param name="index">目标物理页下标，超出范围时选择最近一页。</param>
    private void Publish(ReportLayoutDocument layout, IReadOnlyList<PreviewPage> pages, PrintContinuation? settings, int index)
    {
        CurrentLayout = layout;
        Pages = pages;
        _selected = pages.Count == 0 ? null : pages[Math.Clamp(index, 0, pages.Count - 1)];
        _active = settings;
        Draft = null;
    }

    /// <summary>清除显示页、整单引用和所有断打参数，阻止使用旧批次。</summary>
    private void ClearPages()
    {
        _full = CurrentLayout = null;
        _active = null;
        Draft = null;
        Pages = [];
        _selected = null;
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

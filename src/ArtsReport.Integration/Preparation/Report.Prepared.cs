using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Printing.Platform;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration.Preparation;
using ArtsReport.Integration.ScriptHosting;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;

namespace ArtsReport.Integration;

public partial class Report
{
    private ReportLayoutDocument? _prepared;
    private FpxReportInfo _preparedInfo = new();
    private bool _preparedHasUnmappedMetadata;
    private int _unloadedMaxPages;
    private bool _isLoadPrepared;

    /// <summary>最近一次成功加载是否为准备文件：LoadPrepared成功为true，加载模板或Clear成功为false。准备、追加、导出和参数修改不改变加载来源；失败/取消保留原值。它不是当前缓存有效性，须另查IsPrepared；不表示FPX恢复了可编辑模板。</summary>
    public bool IsLoadPrepared { get { lock (_preparationGate) { ThrowIfDisposed(); return _isLoadPrepared; } } }

    /// <summary>模板持久化的最大准备物理页数，零不限制；追加包含旧页，和本次限页取更严格预算。设置不裁切旧缓存，活动操作时拒绝修改；加载新模板采用其值，Clear重置零。</summary>
    public int MaxPages
    {
        get { lock (_preparationGate) { ThrowIfDisposed(); return _document?.MaxPages ?? _unloadedMaxPages; } }
        set
        {
            lock (_preparationGate)
            {
                ThrowIfDisposed();
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), value, "最大页数不能小于零。");
                EnsurePreparationIdle();
                if (_document is null) _unloadedMaxPages = value; else _document.MaxPages = value;
            }
        }
    }

    /// <summary>是否存在成功准备或加载的预处理结果；模板/参数变更不自动重查，Prepare失败会清空，LoadPrepared失败保留旧结果。</summary>
    public bool IsPrepared { get { ThrowIfDisposed(); return _prepared is not null; } }

    /// <summary>当前已准备的布局；尚未准备时返回null。布局可由宿主编辑，不等同FastReport.PreparedPages类型。</summary>
    public ReportLayoutDocument? PreparedPages { get { ThrowIfDisposed(); return _prepared; } }

    /// <summary>当前准备批次的不可变信息；未准备时为null，改当前模板不更新它，追加保留首批信息。</summary>
    public FpxReportInfo? PreparedReportInfo { get { lock (_preparationGate) { ThrowIfDisposed(); return _prepared is null ? null : _preparedInfo; } } }

    /// <summary>重新准备当前模板。追加时保留各批水印、目录及逻辑页码，将新批次本地的物理页链接移至合并后的页序。</summary>
    /// <param name="append">是否把当前模板生成的页面追加到既有快照后。命名书签和网址按原文保留。</param>
    /// <param name="cancellationToken">可取消本次准备和追加。准备开始后的失败或取消会清除当前可导出的缓存。</param>
    /// <returns>成功发布后的完整布局快照。</returns>
    public Task<ReportLayoutDocument> PrepareAsync(bool append, CancellationToken cancellationToken = default)
        => PrepareCoreAsync(append, null, cancellationToken);

    /// <summary>重新准备最多指定数量的物理页，不追加旧页；在分页阶段停止，成功结果可继续预览、导出和打印。数据读取/排序/汇总及单组件构建仍可能读取全部数据。</summary>
    /// <param name="pagesLimit">正整数页数上限，不是选页范围；少于上限时保留全部实际页。</param>
    /// <param name="cancellationToken">沿用准备取消与结束清理契约；限页本身不设置Aborted。</param>
    /// <returns>本次受限准备结果；后续无上限Prepare不继承该限制。</returns>
    public Task<ReportLayoutDocument> PrepareAsync(int pagesLimit, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pagesLimit);
        return PrepareCoreAsync(false, pagesLimit, cancellationToken);
    }

    /// <summary>按当前模板和数据生成独立断打页，不替换已准备的整单缓存。仅有准备文件时无法重新选择数据行。</summary>
    public Task<ReportLayoutDocument> PrepareContinuationAsync(PrintContinuation continuation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        ThrowIfDisposed();
        if (IsLoadPrepared) throw new InvalidOperationException("断打需要可编辑模板及明细数据，请先加载原模板。");
        return PrepareCoreAsync(false, null, cancellationToken, continuation: continuation);
    }

    /// <summary>普通、追加、断打和限页准备共用脚本和生命周期，断打结果独立返回。</summary>
    private async Task<ReportLayoutDocument> PrepareCoreAsync(bool append, int? pageLimit, CancellationToken cancellationToken, bool refreshing = false, PrintContinuation? continuation = null)
    {
        ThrowIfDisposed();
        using CancellationTokenSource active = BeginPreparation(cancellationToken, new(append, pageLimit, refreshing), out pageLimit);
        ReportLayoutDocument? previous;
        FpxReportInfo previousInfo;
        bool previousMetadata;
        lock (_preparationGate)
        {
            previous = append ? _prepared : null; previousInfo = _preparedInfo;
            previousMetadata = append && _preparedHasUnmappedMetadata;
            if (continuation is null)
            {
                _prepared = null; _preparedInfo = new(); _preparedHasUnmappedMetadata = false;
            }
            _lastPreparationDiagnostic = null;
        }
        bool started = false;
        bool finished = false;
        bool successful = false;
        try
        {
            // 新准备替换上次已编译实例；预取消/失败不能留下旧脚本冒充本次结果。
            SyncScriptParameters();
            EndScriptExecution();
            active.Token.ThrowIfCancellationRequested();
            await InitializeScriptAsync(active.Token).ConfigureAwait(false);
            active.Token.ThrowIfCancellationRequested();
            started = true;
            RaiseStartReport();
            active.Token.ThrowIfCancellationRequested();
            EnsureScriptWorkCompleted();
            ReportLayoutDocument next = await BuildLayoutAsync(active.Token, pageLimit, continuation).ConfigureAwait(false);
            active.Token.ThrowIfCancellationRequested();
            EnsureScriptWorkCompleted();
            if (previous is not null) next = PreparedReportAppender.Append(previous, next, active.Token);
            // 布局、信息和有损保存资格在同一锁内发布，不能让读取方得到跨批次组合。
            lock (_preparationGate)
            {
                active.Token.ThrowIfCancellationRequested(); ThrowIfDisposed();
                if (continuation is null)
                {
                    _preparedInfo = previous is null ? CaptureDocumentInfo() : previousInfo;
                    _prepared = next; _preparedHasUnmappedMetadata = previousMetadata;
                }
                else if (_prepared is not null)
                {
                    // 仅允许从当前整单派生的断打页进入预览输出，不替换可恢复的整单。
                    _continuationOrigins.Add(next, new(_prepared));
                }
            }
            BeginScriptFinishScope();
            finished = true;
            RaiseFinishReport();
            active.Token.ThrowIfCancellationRequested();
            RetainScriptInstance();
            // 两端同时丢弃本次表和最后一行，空闲脚本只保留实例字段与最新参数。
            if (_remoteScript is not null)
                await _remoteScript.SendAsync(ScriptOperation.Retain, "", _scriptContext!, active.Token).ConfigureAwait(false);
            successful = true;
            return next;
        }
        catch (Exception error)
        {
            if (active.IsCancellationRequested) Volatile.Write(ref _aborted, true);
            if (continuation is null)
            {
                lock (_preparationGate) { _prepared = null; _preparedInfo = new(); _preparedHasUnmappedMetadata = false; }
            }
            if (started && !finished)
            {
                BeginScriptFinishScope();
                try { RaiseFinishReport(); }
                catch (Exception cleanupError) { throw new AggregateException("报表准备与结束清理均失败。", error, cleanupError); }
            }
            throw;
        }
        finally
        {
            if (active.IsCancellationRequested) Volatile.Write(ref _aborted, true);
            try { if (!successful) EndScriptExecution(); }
            finally { EndPreparation(active); }
        }
    }

    /// <summary>只渲染已经准备的页面，不访问当前业务数据，不隐式Prepare。</summary>
    public Task<RenderResult> RenderPreparedAsync(RenderFormat format, CancellationToken cancellationToken = default)
        => RenderPreparedAsync(format, null, cancellationToken);

    // 读取/导出在FPX读取期间可继续使用旧缓存；同一锁中取布局与标题，避免导出内容属于旧批而标题属于新批。
    private (ReportLayoutDocument Layout, FpxReportInfo Info) GetPreparedSnapshot()
    {
        lock (_preparationGate)
        {
            ThrowIfDisposed();
            return (_prepared ?? throw new InvalidOperationException("请先成功Prepare或LoadPrepared，再使用预处理结果。"), _preparedInfo);
        }
    }

    /// <summary>在UI线程通过明确支持准备结果的宿主显示现有页面，不隐式Prepare；旧适配器明确拒绝而不回退重查。</summary>
    public Task ShowPreparedAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        ReportLayoutDocument layout = _prepared ?? throw new InvalidOperationException("请先成功Prepare，再显示预处理结果。");
        IPreparedReportWindowService windows = Windows as IPreparedReportWindowService
            ?? throw new InvalidOperationException("当前窗口适配器未实现IPreparedReportWindowService，无法显示准备结果。");
        return windows.ShowPreparedAsync(this, layout, cancellationToken);
    }

    /// <summary>准备结果预览的异步简写，调用方应await；不是FastReport同步返回值的签名替代。</summary>
    public Task ShowPrepared(CancellationToken cancellationToken = default) => ShowPreparedAsync(cancellationToken);

    /// <summary>将准备结果导出到调用方流当前位置，不关闭/清空流；未准备或渲染失败时不写流。</summary>
    public Task ExportAsync(RenderFormat format, Stream stream, CancellationToken cancellationToken = default)
        => ExportAsync(format, stream, null, cancellationToken);

    /// <summary>将准备结果导出到文件，渲染完成后通过临时文件替换，不重复访问业务数据。</summary>
    public Task ExportAsync(RenderFormat format, string path, CancellationToken cancellationToken = default)
        => ExportAsync(format, path, null, cancellationToken);

    /// <summary>经宿主明确授权后打印准备结果，不重新查询数据；结果仍遵守所注入打印后端的能力边界。</summary>
    public async Task<PrintResult> PrintPreparedAsync(PrintOptions? options = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        (ReportLayoutDocument layout, FpxReportInfo info) = GetPreparedSnapshot();
        return await PrintLayoutAsync(layout, info, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按单次选机、准备时的报表设置、系统默认的顺序选择。只在需要时复制，绝不修改调用方设置。</summary>
    /// <param name="options">当前作业明确传入的设置，允许为空。</param>
    /// <param name="info">与本次页面同时冻结的报表信息。</param>
    /// <returns>可交给平台队列或 WPF 对话框的选项。目标为空时由系统解析默认队列。</returns>
    internal static PrintOptions ResolvePrintOptions(PrintOptions? options, FpxReportInfo? info)
    {
        options ??= new();
        if (!string.IsNullOrWhiteSpace(options.PrinterName) || string.IsNullOrWhiteSpace(info?.DefaultPrinterName))
            return options;
        return LayoutPrintDispatcher.CopyPrintOptions(options, info.DefaultPrinterName, options.Copies);
    }

    /// <summary>在拆分联次前固定当前批次的队列，整单和断打使用同一份准备信息。</summary>
    private Task<PrintResult> PrintLayoutAsync(ReportLayoutDocument layout, FpxReportInfo info, PrintOptions? options, CancellationToken cancellationToken)
        => LayoutPrintDispatcher.PrintAsync(_printing, layout, info.Name, ResolvePrintOptions(options, info), cancellationToken);
}

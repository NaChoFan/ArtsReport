using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State.Queries;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private ReportPreviewData? _previewData;
    private ReportDocument? _previewDataOwner;
    private ReportDataSource[] _previewSourceOwners = [];
    private readonly Dictionary<ReportDataSource, SqlPreviewScope> _sqlPreviewScopes = [];
    private bool _requiresPreviewData;
    private int _previewDataVersion;
    private string _previewDataScope = Guid.NewGuid().ToString("N");
    private NativePageNumberFormats? _hostPageNumbers;
    private bool _openedFrx;

    /// <summary>绑定旧桌面窗口提供的页码文字和排版模式，只在本设计器实例有效。更换模式后旧输出不得继续使用。</summary>
    /// <param name="formats">宿主冻结的页码格式，独立设计器和普通桌面入口不传入此项。</param>
    internal void SetHostPageNumbers(NativePageNumberFormats formats)
    {
        _hostPageNumbers = formats;
        InvalidateGeneratedFiles();
        NotifyChanged();
    }

    /// <summary>当前文档会话标识，用于拒绝旧宿主回执；不是网络鉴权凭据，也不写入模板。</summary>
    public string PreviewDataScope => _previewDataScope;

    /// <summary>是否已进入显式会话数据模式；失效/撤销授权后仍禁止回退模板来源。</summary>
    public bool RequiresPreviewData => _requiresPreviewData;

    /// <summary>当前会话是否仍持有显式提供的数据。仅用于判断可用性，不提供行或参数值。</summary>
    internal bool HasPreviewData => _previewData is not null;

    /// <summary>当前显示的是缺少业务记录的 FRX 版式预览，工具栏需持续提示用户。</summary>
    internal bool IsLayoutOnlyPreview { get; private set; }

    /// <summary>接收同源宿主明确提供的预览数据，完整预检成功才发布；不改模板、保存点或撤销栈。</summary>
    /// <param name="content">版本1的受限JSON信封，不是数据源文件路径。</param>
    /// <returns>成功为true，失败记录中文错误并保持预览锁定，旧数据及旧输出不再可用。</returns>
    public Task<bool> ApplyPreviewDataAsync(string content) => ApplyPreviewDataAsync(content, _previewDataScope);

    /// <summary>按宿主捕获的文档会话接收数据；旧会话在解析前拒绝，不撤销当前文档的数据。</summary>
    /// <param name="content">受限JSON信封。</param>
    /// <param name="expectedScope">成功打开模板后捕获的PreviewDataScope，不可用新会话标识重试旧请求。</param>
    /// <returns>当前会话数据完整预检成功为true。</returns>
    public Task<bool> ApplyPreviewDataAsync(string content, string expectedScope)
        => ApplyPreviewDataAsync(content, expectedScope, null);

    /// <summary>对预览输入做完整预检，只发布仍有效的样本和对应的试运行身份。</summary>
    /// <param name="content">本次临时数据的 JSON 信封。</param>
    /// <param name="expectedScope">接收数据时的文档会话。</param>
    /// <param name="trial">仅从 SQL 试运行加载时提供；其他来源保持原有授权行为。</param>
    /// <returns>样本已绑定当前文档时返回真；失败时保持受控模式。</returns>
    private async Task<bool> ApplyPreviewDataAsync(string content, string expectedScope, SqlPreviewTrial? trial)
    {
        if (!string.Equals(expectedScope, _previewDataScope, StringComparison.Ordinal)) throw new InvalidOperationException("预览数据属于过期文档会话，未改变当前数据。");
        if (IsBusy) throw new InvalidOperationException("设计器正在处理其他操作。");
        ReportDocument owner = Report;
        ResetPreviewData(true);
        IsBusy = true;
        int version = _previewDataVersion;
        try
        {
            NotifyChanged();
            ReportPreviewData candidate = ReportPreviewData.Parse(owner, content);
            await candidate.ResolveAsync(owner).ConfigureAwait(false);
            EnsurePreviewDataVersion(version);
            if (!ReferenceEquals(owner, Report)) throw new ReportDataSourceException("报告已切换，请重新提供预览会话数据。");
            if (trial is not null && !IsCurrentSqlTrial(trial)) throw new ReportDataSourceException(ExpiredSqlTrial);
            PublishPreviewData(owner, candidate);
            _appliedSqlTrial = trial;
            ErrorMessage = null;
            StatusMessage = "已接收临时预览数据；数据不会写入模板。";
            return true;
        }
        catch (ReportDataSourceException error) { SetError("接收预览数据失败：" + error.Message); return false; }
        finally { IsBusy = false; NotifyChanged(); }
    }

    /// <summary>撤销数据授权并清旧输出；当前文档保持受控模式，必须重新提供数据，不自动回退SQL/文件。</summary>
    public void RevokePreviewData()
    {
        ResetPreviewData(true, true);
        NotifyChanged();
    }

    /// <summary>换文档时释放会话；撤销快照仅记录是否需授权，不保存业务行或参数覆盖。</summary>
    private void ResetPreviewData(bool required, bool advanceScope = false)
    {
        _detailPreviewData.Clear();
        if (advanceScope)
        {
            _previewDataScope = Guid.NewGuid().ToString("N");
            _matrixDetailFiles.Clear();
            _matrixDetailOwner = null;
        }
        _requiresPreviewData = required;
        _previewData = null;
        _previewDataOwner = null;
        _previewSourceOwners = [];
        DiscardSqlPreview();
        _appliedSqlTrial = null;
        SqlPreviewSummary = null;
        _sqlPreviewScopes.Clear();
        InvalidateGeneratedFiles();
    }

    /// <summary>使正在生成的旧版本和已生成的链接同时失效，保留当前预览数据授权。</summary>
    private void InvalidateGeneratedFiles()
    {
        _previewDataVersion++;
        Continuation = null;
        IsLayoutOnlyPreview = false;
        EndInteractivePreview();
        ClearGeneratedDownloads();
    }

    /// <summary>切换预览输入或展开状态后，旧下载地址不再对应当前输出，调用方需重新导出。</summary>
    private void ClearGeneratedDownloads()
    {
        PdfDataUrl = null; XlsxDataUrl = null; DocxDataUrl = null;
        CsvDataUrl = null; SvgDataUrl = null; PngDataUrl = null;
        OdsDataUrl = OdtDataUrl = RtfDataUrl = XmlDataUrl = null;
        _additionalDownloads.Clear();
    }

    /// <summary>判断独立打开的 FRX 是否只有对象字典。断打和受控会话必须使用实际提供的记录。</summary>
    /// <returns>至少有一个启用的对象源且不混用其他来源时，才允许整单 HTML 预览填充空行。</returns>
    private bool CanPreviewFrxLayout()
    {
        if (!_openedFrx || _requiresPreviewData || _hostPageNumbers is not null || Continuation is not null) return false;
        var enabled = Report.DataSources.Where(source => source.Enabled);
        return enabled.Any() && enabled.All(source => source.Kind == ReportDataSourceKind.Object);
    }

    /// <summary>空白版式不勾选事件驱动的业务选项。显式 FRX 会话还可核对宿主实际提供的字段。</summary>
    /// <param name="owner">本轮排版的模板。</param>
    /// <param name="context">本次取数结果，不保留到下一轮。</param>
    /// <param name="layoutOnly">是否正在查看无记录的版式。</param>
    /// <returns>本次排版可用的显示值提供器，无匹配规则时为空。</returns>
    private Func<ReportComponent, ReportExecutionContext, object?>? CreatePreviewDisplayRules(
        ReportDocument owner, ReportExecutionContext context, bool layoutOnly)
    {
        if (layoutOnly)
            return static (component, _) => component is CheckBoxObject { ScriptEvents.Count: > 0 } ? false : null;
        var rules = _openedFrx && _requiresPreviewData
            ? NativeDisplayRules.CreateForPreview(owner, context)
            : NativeDisplayRules.Create(owner);
        if (_mapTitle is not { } title || !ReferenceEquals(owner, _matrixDetailView)) return rules;
        return (component, execution) => component is TextObject text && text.AllowExpressions &&
            string.IsNullOrEmpty(text.Expression) && text.Text.Contains(title.Expression, StringComparison.Ordinal)
            ? text.Text.Replace(title.Expression, title.Label, StringComparison.Ordinal)
            : rules?.Invoke(component, execution);
    }

    /// <summary>为设计器预览和导出解析本次数据。受控会话只能使用宿主提供的快照。</summary>
    /// <param name="owner">字体准备完成后已核对身份的当前报表。</param>
    /// <param name="layoutOnly">仅独立 FRX 版式预览可用一行空字段保留明细带，不修改数据字典。</param>
    /// <returns>按本次数据创建的独立运行上下文。</returns>
    /// <exception cref="ReportDataSourceException">临时授权失效、缺少对象源记录或解析失败。</exception>
    private Task<ReportExecutionContext> ResolvePreviewDataAsync(ReportDocument owner, bool layoutOnly)
    {
        if (_matrixDetailView is { } detail && ReferenceEquals(owner, _matrixDetailOwner)
            && _detailPreviewData.TryGetValue(detail, out var records))
        {
            if (records is null) throw new ReportDataSourceException("明细数据预检未通过，请在超链接属性中重新选择。");
            return records.ResolveAsync(detail);
        }
        if (_requiresPreviewData)
        {
            if (_appliedSqlTrial is { } trial && !IsCurrentSqlTrial(trial))
                throw new ReportDataSourceException(ExpiredSqlTrial);
            if (_previewData is null || !ReferenceEquals(_previewDataOwner, owner) ||
                _previewSourceOwners.Any(source => !owner.DataSources.Contains(source)))
                throw new ReportDataSourceException("当前预览数据授权已失效。请由宿主重新提供数据，或重新运行查询。");
            return _previewData.ResolveAsync(owner);
        }

        if (layoutOnly)
        {
            // 空表会让明细带整体消失。每个对象源只为本次排版提供一个空行，不能发布为宿主快照。
            ReportDataResolveOptions options = new();
            foreach (var source in owner.DataSources.Where(source => source.Enabled))
            {
                ReportDataRow row = new();
                foreach (var field in source.Fields.Where(field => field.Enabled))
                    row.Set(field.Name, null);
                options.ObjectSources[source.Name] = new[] { row };
            }
            return _dataService.ResolveAsync(owner, options);
        }

        // 字典只声明对象源的字段。一次列出所有缺少数据的对象源，避免用户误改已经绑定的 Fields 表达式。
        string[] missing = owner.DataSources.Where(source => source.Enabled && source.Kind == ReportDataSourceKind.Object)
            .Select(source => source.Name).ToArray();
        if (missing.Length > 0)
            throw new ReportDataSourceException($"对象数据源「{string.Join("」、「", missing)}」缺少预览数据。字段定义不包含记录。请由宿主提供所有已启用的对象数据源。");
        return _dataService.ResolveAsync(owner);
    }

    /// <summary>仅发布已完整预检的快照；调用方必须先确认报告/请求世代未变化。</summary>
    private void PublishPreviewData(ReportDocument owner, ReportPreviewData candidate)
    {
        _requiresPreviewData = true;
        _previewData = candidate;
        _previewDataOwner = owner;
        _previewSourceOwners = owner.DataSources.Where(source => source.Enabled).ToArray();
        foreach (var source in _previewSourceOwners)
            if (source.Kind == ReportDataSourceKind.Sql && ResolveConnectionForDataSource(source) is { Enabled: true } connection)
                _sqlPreviewScopes[source] = new SqlPreviewScope(source, connection);
    }

    /// <summary>导出/准备完成后复核世代，防止撤销授权或切换报告后迟到结果重新显示。</summary>
    private void EnsurePreviewDataVersion(int version)
    {
        if (version != _previewDataVersion) throw new ReportDataSourceException("报告或预览数据授权已变化，请重新生成预览。");
    }
}

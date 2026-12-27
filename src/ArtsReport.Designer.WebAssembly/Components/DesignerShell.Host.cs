using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>向同源嵌入宿主提供模板打开与导出；仍复用统一状态、格式与未保存保护。</summary>
public partial class DesignerShell
{
    private DotNetObjectReference<DesignerShell>? _hostReference;
    private bool _hostSavingEnabled;

    /// <summary>旧桌面宿主在打开模板前指定本窗口的页码资源。该设置不授予脚本执行权限。</summary>
    /// <param name="page">仅含当前页的文字格式。</param>
    /// <param name="pageOf">含当前页及总页数的文字格式。</param>
    /// <exception cref="InvalidOperationException">正忙时拒绝在输出途中更换显示策略。</exception>
    [JSInvokable]
    public void ConfigureLegacyPreview(string page, string pageOf)
    {
        if (_fileOperationBusy || State.IsBusy) throw new InvalidOperationException("设计器正在处理其他操作。");
        State.SetHostPageNumbers(new(page, pageOf));
    }

    /// <summary>同源宿主明确提供临时JSON数据；模板保存与数据会话相互独立。</summary>
    /// <param name="scope">成功打开模板后捕获的文档会话标识。</param>
    /// <param name="content">受限版本1数据/参数信封，不是路径或URL。</param>
    [JSInvokable]
    public async Task<bool> SetHostPreviewDataAsync(string scope, string content)
    {
        if (_fileOperationBusy || State.IsBusy) throw new InvalidOperationException("设计器正在处理其他操作。");
        return await State.ApplyPreviewDataAsync(content, scope);
    }

    /// <summary>立即撤销会话数据，清除旧预览和下载结果；晚到的准备不能重新发布旧值。</summary>
    /// <param name="scope">必须仍属于当前文档，旧宿主消息不能清除新文档数据。</param>
    [JSInvokable]
    public void RevokeHostPreviewData(string scope)
    {
        if (scope != State.PreviewDataScope) throw new InvalidOperationException("预览数据会话已过期。");
        State.RevokePreviewData();
    }

    /// <summary>提供当前文档会话标识；仅用于迟到消息隔离，不代表用户身份鉴权。</summary>
    [JSInvokable]
    public string GetHostPreviewDataScope() => State.PreviewDataScope;

    private async Task InitializeHostAsync()
    {
        _hostReference = DotNetObjectReference.Create(this);
        await JavaScript.InvokeVoidAsync("artsReportHost.attach", _hostReference);
    }

    /// <summary>打开宿主提供的模板；拒绝替换未保存文档或解析失败时保留现有状态。</summary>
    [JSInvokable]
    public Task<bool> OpenHostTemplateAsync(string content, string fileName) => OpenHostTemplateCoreAsync(content, fileName, null);

    /// <summary>同一调用配对模板与数据，避免打开A后误用已切换B的会话标识。</summary>
    /// <param name="content">模板正文。</param>
    /// <param name="fileName">格式提示名称。</param>
    /// <param name="previewData">宿主显式提供的临时JSON信封。</param>
    [JSInvokable]
    public Task<bool> OpenHostTemplateWithPreviewDataAsync(string content, string fileName, string previewData)
    {
        ArgumentNullException.ThrowIfNull(previewData);
        return OpenHostTemplateCoreAsync(content, fileName, previewData);
    }

    private async Task<bool> OpenHostTemplateCoreAsync(string content, string fileName, string? previewData)
    {
        if (_fileOperationBusy || State.IsBusy) throw new InvalidOperationException("设计器正在处理其他操作。");
        if (System.Text.Encoding.UTF8.GetByteCount(content) > MaximumTemplateBytes)
            throw new InvalidOperationException("模板超过设计器读取上限。");
        _fileOperationBusy = true;
        try
        {
            if (!await ConfirmReplaceAsync()) return false;
            if (previewData is null) await State.OpenTemplateAsync(content, fileName);
            else await State.OpenTemplateWithPreviewDataAsync(content, fileName, previewData);
            if (State.ErrorMessage is not null) throw new InvalidOperationException(State.ErrorMessage);
            await ResetSaveTargetAsync();
            _templateFileName = fileName;
            _templateContent = content;
            _templateDownloadUrl = null;
            _showPreviewPanel = false;
            return true;
        }
        finally { _fileOperationBusy = false; StateHasChanged(); }
    }

    /// <summary>按宿主文件名导出当前设计；仅传回内存内容，不冒充磁盘保存。</summary>
    [JSInvokable]
    public async Task<string> ExportHostTemplateAsync(string fileName)
    {
        if (_fileOperationBusy || State.IsBusy) throw new InvalidOperationException("设计器正在处理其他操作。");
        string content = await State.SaveTemplateAsync(fileName);
        if (State.ErrorMessage is not null) throw new InvalidOperationException(State.ErrorMessage);
        return content;
    }

    /// <summary>由同源产品宿主启用保存回写；独立浏览器与旧宿主不隐式切换保存目标。</summary>
    [JSInvokable]
    public void ConfigureHostSavingAsync(bool enabled)
    {
        _hostSavingEnabled = enabled;
        StateHasChanged();
    }

    /// <summary>关闭提示与工具栏共用唯一保存流程；返回true表示宿主已成功持久化当前草稿。</summary>
    [JSInvokable]
    public Task<bool> SaveHostTemplateAsync() => SaveHostedTemplateAsync(false);

    private async Task<bool> SaveHostedTemplateAsync(bool copy)
    {
        if (!_hostSavingEnabled || _fileOperationBusy || State.IsBusy) return false;
        _fileOperationBusy = true;
        try
        {
            string snapshot = await State.CaptureSavePointAsync();
            string content = await State.SaveTemplateAsync("report.artsreport.json");
            if (State.ErrorMessage is not null) throw new InvalidOperationException(State.ErrorMessage);
            string status = await JavaScript.InvokeAsync<string>("artsReportHost.save", content, copy);
            if (status == "cancelled") { State.ReportFileStatus("已取消另存副本，未改变当前报表的保存状态。"); return false; }
            if (copy)
            {
                if (status != "copied") throw new InvalidOperationException("产品未确认副本保存。");
                State.ReportFileStatus("模板副本已保存；当前模板的保存目标保持不变。");
                return false; // 副本不代表宿主Report已接受当前草稿，不能清除星号。
            }
            if (status != "saved") throw new InvalidOperationException("产品未确认报表回写。");
            bool clean = await State.ConfirmHostSavedAsync(snapshot);
            State.ReportFileStatus(clean ? "模板文件已保存：" + (await JavaScript.InvokeAsync<string?>("artsReportHost.getSavedPath") ?? "当前文件") : "文件已保存，但当前页面还有后续修改。");
            return clean;
        }
        catch (Exception error) when (error is JSException or InvalidOperationException)
        {
            State.ReportFileStatus($"保存失败：{error.Message}。修改仍保留，可重试。");
            return false;
        }
        finally { _fileOperationBusy = false; StateHasChanged(); }
    }

    /// <summary>供宿主关闭嵌入页面前检查未保存修改。</summary>
    [JSInvokable]
    public bool HasHostChanges() => State.HasUnsavedChanges;
}

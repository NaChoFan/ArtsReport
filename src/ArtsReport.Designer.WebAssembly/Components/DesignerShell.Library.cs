using ArtsReport.Designer.WebAssembly.State.Templates;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>在单一画布中切换本地文件和服务端模板；模板解析、快照和未保存检查仍走原设计器流程。</summary>
public partial class DesignerShell
{
    private TemplateLibraryModel? _library;
    private ElementReference _libraryDialog;
    private bool _localTemplate;
    private string _pendingCode = "";

    /// <summary>同源服务可用且没有外部宿主接管时才显示服务端功能。</summary>
    private bool HasLibrary => _library is not null && !_hostSavingEnabled;

    /// <summary>本地文件始终使用文件工作流。连接服务后新建报表默认入库。</summary>
    private bool SaveToLibrary => HasLibrary && !_localTemplate;

    /// <summary>显示当前编辑的业务身份及保存基准，刷新列表不会悄悄更改画布版本。</summary>
    private string DocumentTitle => HasLibrary && _library?.Current is { } current
        ? $"{current.Name} · {current.Code} · v{current.Version} · {current.Publication}"
        : State.Report.Name;

    /// <summary>首次挂载后异步发现服务；嵌入宿主和静态网站无需服务器即可继续操作本地文件。</summary>
    private async Task DetectLibraryAsync()
    {
        if (_hostSavingEnabled) return;
        TemplateServerInfo? info;
        try { info = await JavaScript.InvokeAsync<TemplateServerInfo?>("artsReportLibrary.discover"); }
        catch (JSException) { return; }
        if (info is null || _hostSavingEnabled) return;
        _library = new TemplateLibraryModel(JavaScript, info);
        StateHasChanged();
        if (info.Open && !_fileOperationBusy && !State.IsBusy)
        {
            _pendingCode = info.Code;
            await OpenLibraryAsync();
            StateHasChanged();
        }
    }

    /// <summary>从模板库创建空白报表，沿用文件页的未保存检查和新建规则。</summary>
    private async Task NewLibraryTemplateAsync()
    {
        await CloseLibraryAsync();
        await NewReportAsync();
    }

    /// <summary>打开模板库时重新获取列表，显式指定模板编码时直接取得详情。</summary>
    private Task OpenLibraryAsync() => RunLibraryAsync(async library =>
    {
        library.Draft = null;
        if (library.NeedsToken) await ShowLibraryAsync();
        else if (_pendingCode.Length > 0) await OpenRequestedTemplateAsync(library);
        else
        {
            await ShowLibraryAsync();
            await library.RefreshAsync();
        }
    });

    /// <summary>验证页面内令牌，登录后再继续启动时的打开请求或待提交的新建表单。</summary>
    private Task ConnectLibraryAsync() => RunLibraryAsync(async library =>
    {
        ServerTemplate? draft = library.Draft;
        await library.RefreshAsync(authenticate: true);
        library.Draft = draft;
        await OpenRequestedTemplateAsync(library);
    });

    /// <summary>启动请求仅消耗一次，手动重新打开模板库时不重放链接。</summary>
    /// <param name="library">当前编辑器会话。</param>
    private async Task OpenRequestedTemplateAsync(TemplateLibraryModel library)
    {
        string code = _pendingCode;
        _pendingCode = "";
        if (code.Length > 0) await LoadServerTemplateAsync(library, code);
    }

    /// <summary>切换前提示放弃本地变更；校验、解析完成前保留原绑定。打开旧版本只回填画布。</summary>
    /// <param name="library">当前会话。</param>
    /// <param name="code">所选业务编码。</param>
    /// <param name="version">待恢复的历史版本，零表示打开最新版本。</param>
    private async Task LoadServerTemplateAsync(TemplateLibraryModel library, string code, int version = 0)
    {
        if (!await ConfirmReplaceAsync()) return;
        ServerTemplate entry = await library.ReadAsync(code, version);
        if (!HasLibrary || !IsTemplateFileName(entry.FileName)) throw new InvalidOperationException("模板格式或保存目标无效。");
        await State.OpenTemplateAsync(entry.Content, entry.FileName, _restoreNativeCellPadding);
        if (State.ErrorMessage is not null) throw new InvalidOperationException(State.ErrorMessage);
        await ResetSaveTargetAsync(local: false);
        _templateFileName = entry.FileName;
        _templateContent = entry.Content;
        _showPreviewPanel = false;
        if (version > 0 && library.History is { } baseline)
        {
            // 保留列表中的最新版本作为提交基准，期间发生的并发修改由服务器拒绝。
            entry.Version = baseline.Version;
            State.MarkHostDraftUnsaved();
            State.ReportFileStatus($"已恢复 v{version} 到画布，保存草稿后生成新版本。");
        }
        library.Current = entry;
        await CloseLibraryAsync();
    }

    /// <summary>把新建文档或本地文件另存入库；已有模板的普通保存沿用原编码、文件格式和版本。</summary>
    /// <param name="copy">是否强制输入新的编码。</param>
    private Task RequestLibrarySaveAsync(bool copy) => RunLibraryAsync(async library =>
    {
        _pendingCode = "";
        if (!copy && library.Current is { } current)
        {
            library.Draft = null;
            if (library.NeedsToken) { await ShowLibraryAsync(); return; }
            await CommitTemplateAsync(library, current);
            return;
        }
        library.Draft = new ServerTemplate
        {
            Name = library.Current?.Name ?? State.Report.Name,
            Category = library.Current?.Category,
            FileName = library.Current?.FileName ?? Path.GetFileName(_templateFileName)
        };
        await ShowLibraryAsync();
    });

    /// <summary>保存到服务端，仅凭正确的版本回执切换当前保存目标和登记保存点。</summary>
    /// <param name="library">与当前页面绑定的模板库。</param>
    /// <param name="target">保存前的模板身份、新建或编辑信息表单。</param>
    private async Task CommitTemplateAsync(TemplateLibraryModel library, ServerTemplate target)
    {
        if (target.Version > 0 && (library.Current is not { } current ||
            !current.Matches(target.Code) || current.Version != target.Version || current.FileName != target.FileName))
            throw new InvalidOperationException("当前画布已切换，请重新打开要修改的模板。");
        if (!IsTemplateFileName(target.FileName)) throw new InvalidOperationException("文件名必须以 .json、.xml 或 .frx 结尾。");
        string snapshot = await State.CaptureSavePointAsync();
        string content = await State.SaveTemplateAsync(target.FileName);
        if (State.ErrorMessage is not null) throw new InvalidOperationException(State.ErrorMessage);
        ServerTemplate saved = await library.SaveAsync(target, content);
        if (!HasLibrary) return;
        if (target.Version == 0) await ResetSaveTargetAsync(local: false);
        library.Current = saved;
        library.Draft = null;
        _templateFileName = saved.FileName;
        _templateContent = content;
        bool clean = await State.ConfirmHostSavedAsync(snapshot);
        State.ReportFileStatus($"已保存 {saved.Code} 草稿 v{saved.Version}。" +
            (clean ? "发布后用于业务打印。" : "画布仍有后续修改。"));
        await CloseLibraryAsync();
    }

    /// <summary>明确提示发布的是库中快照，防止用户把画布后续修改误当成已发布。</summary>
    /// <param name="item">要发布的列表行。</param>
    private Task PublishTemplateAsync(ServerTemplate item) => RunLibraryAsync(async library =>
    {
        string notice = $"确认发布 {item.Name}（{item.Code}）v{item.Version} 用于业务打印？画布上未保存的修改不会发布。";
        if (!await JavaScript.InvokeAsync<bool>("confirm", notice)) return;
        await library.PublishAsync(item);
        State.ReportFileStatus($"已发布 {item.Code} v{item.Version}。");
    });

    /// <summary>删除前确认编码和版本；若正编辑这份报表，改为未绑定的新草稿。</summary>
    /// <param name="item">待删除的列表行。</param>
    private Task DeleteTemplateAsync(ServerTemplate item) => RunLibraryAsync(async library =>
    {
        if (!await JavaScript.InvokeAsync<bool>("confirm", $"确认删除 {item.Name}（{item.Code}）及其历史版本？业务将无法继续使用此编码打印。")) return;
        await library.DeleteAsync(item);
        if (library.Current?.Matches(item.Code) == true)
        {
            library.Current = null;
            State.MarkHostDraftUnsaved();
            State.ReportFileStatus("服务端模板已删除，当前画布保留为未保存草稿。");
        }
    });

    /// <summary>阻止异步任务交错写入其他文档，出错保留原画布和版本，不自动覆盖冲突版本。</summary>
    /// <param name="operation">单一模板管理操作。</param>
    private async Task RunLibraryAsync(Func<TemplateLibraryModel, Task> operation)
    {
        if (_library is not { } library || _hostSavingEnabled || _fileOperationBusy || State.IsBusy) return;
        _fileOperationBusy = true;
        library.Error = null;
        try { await operation(library); }
        catch (Exception error) when (error is JSException or InvalidOperationException or System.Text.Json.JsonException)
        {
            library.Error = error.Message.Split('\n')[0];
            if (library.RequiresToken && await JavaScript.InvokeAsync<bool>("artsReportLibrary.needsToken"))
                await library.SignOutAsync();
            State.ReportFileStatus(library.Error);
            await ShowLibraryAsync();
        }
        finally { _fileOperationBusy = false; }
    }

    /// <summary>显示原生模态窗口，沿用文件工具的键盘焦点规则。</summary>
    private Task ShowLibraryAsync() => JavaScript.InvokeVoidAsync("artsReportFiles.showDialog", _libraryDialog).AsTask();

    /// <summary>关闭时由浏览器将焦点交还当前编辑器。</summary>
    private Task CloseLibraryAsync() => JavaScript.InvokeVoidAsync("artsReportFiles.closeWizard", _libraryDialog).AsTask();
}

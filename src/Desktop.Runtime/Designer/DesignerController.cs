using System.Text.Json;
using ArtsReport.Desktop.Shared.Designer;
using ArtsReport.Scripting.DisplayRules;
namespace ArtsReport.Desktop.Runtime.Designer;

/// <summary>管理 WPF 和 Avalonia 设计会话的打开、保存及关闭流程。</summary>
internal sealed class DesignerController : IDisposable
{
    private readonly Integration.Report _report;
    private readonly NativePageNumberFormats? _pageNumbers;
    private readonly string _origin, _post;
    private readonly Func<string, Task> _execute;
    private readonly Func<Task<string?>> _chooseCopy;
    private readonly Action<string> _status;
    private readonly Action _saved;
    private readonly CancellationTokenSource _lifetime;
    private readonly Dictionary<string, TaskCompletionSource<JsonElement>> _calls = [];
    private readonly HashSet<string> _saveIds = [];
    private readonly string _session = Guid.NewGuid().ToString("N");
    private bool _ready, _saving;
    internal Task PendingSave { get; private set; } = Task.CompletedTask;
    internal CancellationToken Token => _lifetime.Token;
    internal DesignerController(Integration.Report report, string origin, string post, Func<string, Task> execute,
        Func<Task<string?>> chooseCopy, Action<string> status, Action saved, CancellationToken token,
        NativePageNumberFormats? pageNumbers = null)
    {
        _report=report; _origin=origin; _post=post; _execute=execute; _chooseCopy=chooseCopy; _status=status; _saved=saved;
        _pageNumbers=pageNumbers;
        _lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
    }
    /// <summary>打开本次模板并启用保存，确认只编辑字段时省略整份自动快照。</summary>
    /// <param name="confirmSchemaOnly">宿主的容量确认入口。无交互调用保持超限错误。</param>
    /// <returns>文档已就绪时返回真。用户取消时返回假，不向浏览器传递任何模板或样本。</returns>
    internal async Task<bool> OpenAsync(Func<string, Task<bool>>? confirmSchemaOnly = null)
    {
        var input = await _report.GetInteractiveDesignerInputAsync(confirmSchemaOnly, Token);
        if (input is null) return false;
        // 一个调用同时配对模板/数据；缺少新版桥接时明确失败，不静默回退模板取数。
        string open=input.PreviewDataContent is null
            ? $"open({DesignerBridgeProtocol.EncodeString(input.TemplateContent)}, 'report.artsreport.json')"
            : $"openWithPreviewData({DesignerBridgeProtocol.EncodeString(input.TemplateContent)}, 'report.artsreport.json', {DesignerBridgeProtocol.EncodeString(input.PreviewDataContent)})";
        // 仅旧版 WPF 窗口显式传入页码文字。JSON 序列化对语言资源转义，普通宿主继续使用原有的打开请求。
        string preview = _pageNumbers is null ? "" :
            $"await window.artsReportHost.configureLegacyPreview({DesignerBridgeProtocol.EncodeString(_pageNumbers.Page)}, {DesignerBridgeProtocol.EncodeString(_pageNumbers.PageOf)}); ";
        var opened=await CallAsync($"await window.artsReportHost.ready; {preview}return await window.artsReportHost.{open};");
        if(opened.ValueKind!=JsonValueKind.True) throw new InvalidOperationException("设计器未接受当前模板。");
        await CallAsync($"await window.artsReportHost.enableSaving('{_session}', {_post}); return true;");
        Token.ThrowIfCancellationRequested(); _ready=true;
        _status(_report.FileName is { } path ? "保存将写入模板文件：" + path : "新模板保存到程序目录 ReportTemp。");
        return true;
    }
    /// <summary>一次解析后分发保存请求和脚本回执，忽略未知来源和已结束的请求。</summary>
    /// <param name="source">当前窗口报告的消息来源。</param>
    /// <param name="body">设计器发出的 JSON 消息正文。</param>
    internal void Receive(string source, string body)
    {
        if (_lifetime.IsCancellationRequested) return;
        try
        {
            using var message = DesignerBridgeProtocol.ParseMessage(source, body, _origin);
            if (message is null) return;
            var root = message.RootElement;
            var save = DesignerBridgeProtocol.ReadSave(root, _session);
            if (save is not null)
            {
                if (!_ready || _saving || !_saveIds.Add(save.Id)) return;
                if (_saveIds.Count > 4096) throw new InvalidOperationException("保存次数超过限制，请保存后重新打开。");
                _saving = true;
                PendingSave = SaveAsync(save);
                return;
            }
            var dbRequest = DesignerBridgeProtocol.ReadDatabase(root, _session);
            if (dbRequest is not null)
            {
                if (!_ready || !_saveIds.Add(dbRequest.Id)) return;
                if (_saveIds.Count > 4096) throw new InvalidOperationException("设计器消息次数超过限制，请重新打开设计器。");
                _ = HandleDatabaseAsync(dbRequest);
                return;
            }

            var requestId = DesignerBridgeProtocol.GetRequestId(root);
            if (requestId is null || !_calls.TryGetValue(requestId, out var pending)) return;
            try
            {
                pending.TrySetResult(DesignerBridgeProtocol.ReadMatchedResult(root));
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            {
                pending.TrySetException(error);
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            _status("拒绝无效设计消息：" + error.Message);
        }
    }
    private async Task HandleDatabaseAsync(DesignerDatabaseRequest request)
    {
        string? responseJson = null;
        string? error = null;
        try
        {
            Token.ThrowIfCancellationRequested();
            responseJson = await _report.ExecuteDatabaseActionAsync(request.Action, request.PayloadJson, Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
        catch (Exception failure) { error = failure.Message; }
        try
        {
            if (!_lifetime.IsCancellationRequested)
                await _execute($"window.artsReportHost.finishDatabase('{_session}','{request.Id}',{DesignerBridgeProtocol.EncodeString(responseJson)},{DesignerBridgeProtocol.EncodeString(error)});");
        }
        catch (Exception failure)
        {
            if (!_lifetime.IsCancellationRequested) _status("数据库操作回执未送达：" + failure.Message);
        }
    }
    private async Task SaveAsync(DesignerSaveRequest request)
    {
        string status="cancelled"; string? error=null;string? filePath=null;
        try
        {
            Token.ThrowIfCancellationRequested();
            if(request.Copy)
            {
                using Integration.Report copy=new();
                await copy.LoadContentAsync(request.Content,"report.artsreport.json",Token);
                string? path=await _chooseCopy(); Token.ThrowIfCancellationRequested();
                if(path is not null)
                {
                    // 副本不走当前模板的保护与保存回执，不能借此覆盖已打开的原件。
                    string target=Path.GetFullPath(path);
                    if(string.Equals(target,_report.FileName,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))
                        throw new InvalidOperationException("副本不能覆盖当前模板，请选择其他文件名。");
                    await copy.SaveAsync(target,Token);filePath=target; status="copied";
                }
            }
            else { filePath=await _report.SaveDesignerContentAsync(request.Content,Token); _saved(); status="saved"; }
            _status(status switch { "saved"=>"模板已保存："+filePath,"copied"=>"副本已保存，当前报表提交状态保持不变。",_=>"已取消另存副本。" });
        }
        catch(OperationCanceledException) when(_lifetime.IsCancellationRequested) { }
        catch(Exception failure) { error=failure.Message; _status("保存失败，编辑内容保留，可重试："+error); }
        try { if(!_lifetime.IsCancellationRequested) await _execute($"window.artsReportHost.finishSave('{_session}','{request.Id}',{DesignerBridgeProtocol.EncodeString(status)},{DesignerBridgeProtocol.EncodeString(error)},{DesignerBridgeProtocol.EncodeString(filePath)});"); }
        catch(Exception failure) { if(!_lifetime.IsCancellationRequested) _status("保存回执未送达，请核对报表后重试："+failure.Message); }
        finally { _saving=false; }
    }
    internal async Task<bool> CanCloseAsync(Func<Task<CloseChoice>> choose)
    {
        if(!_ready||_lifetime.IsCancellationRequested) return true;
        if(_saving) return false;
        if(!(await CallAsync("return await window.artsReportHost.hasChanges();")).GetBoolean()) return true;
        var answer=await choose();
        if(answer==CloseChoice.Discard) return true;
        return answer==CloseChoice.Save&&(await CallAsync("return await window.artsReportHost.requestSave();")).ValueKind==JsonValueKind.True;
    }
    internal async Task<JsonElement> CallAsync(string body)
    {
        Token.ThrowIfCancellationRequested(); string id=Guid.NewGuid().ToString("N");
        TaskCompletionSource<JsonElement> pending=new(TaskCreationOptions.RunContinuationsAsynchronously); _calls.Add(id,pending);
        try
        {
            await _execute("(async()=>{const post="+_post+";try{const value=await(async()=>{"+body+"})();post({id:'"+id+"',value:value??null});}catch(e){post({id:'"+id+"',error:String(e)});}})();");
            return await pending.Task.WaitAsync(TimeSpan.FromSeconds(120),Token);
        }
        finally { _calls.Remove(id); }
    }
    internal void Cancel()=>_lifetime.Cancel();
    /// <summary>取消当前会话中的操作，并释放关联的取消令牌源。</summary>
    public void Dispose() { _lifetime.Cancel(); _lifetime.Dispose(); }
}

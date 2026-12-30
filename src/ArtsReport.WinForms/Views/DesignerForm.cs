using System.Text.Json;
using ArtsReport.Desktop.Shared.Designer;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ArtsReport.WinForms.Views;

// 产品自带的WASM设计窗口。保存统一从设计器进入，不在外层再放一个“保存并返回”。
internal sealed class DesignerForm : Form
{
    private const string Origin = "https://artsreport.example";
    private readonly Integration.Report _report;
    private readonly CancellationTokenSource _lifetime;
    private readonly WebView2 _browser = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new() { Text = "正在加载设计器…", Dock = DockStyle.Bottom, Height = 24 };
    private readonly string _saveSession = Guid.NewGuid().ToString("N");
    private readonly HashSet<string> _saveIds = new(StringComparer.Ordinal);
    private Task _initialization = Task.CompletedTask;
    private Task _saving = Task.CompletedTask;
    private Task _closeCheck = Task.CompletedTask;
    private bool _ready, _allowClose, _saveInProgress, _closeInProgress;

    internal DesignerForm(Integration.Report report, CancellationToken token)
    {
        _report = report;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Text = "ArtsReport · 报表设计";
        if (WindowIconProvider.DefaultIcon is { } icon) Icon = icon;
        Width = 1250; Height = 850; StartPosition = FormStartPosition.CenterParent;
        Controls.Add(_browser); Controls.Add(_status);
        Shown += (_, _) =>
        {
            if (_lifetime.IsCancellationRequested) { Close(); return; }
            _initialization = RunGuardedAsync(InitializeAsync);
        };
    }

    internal Task Completion => Task.WhenAll(_initialization, _saving, _closeCheck);
    internal Exception? Failure { get; private set; }

    internal void RequestCancellation()
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        try { BeginInvoke((Action)Close); }
        catch (InvalidOperationException) when (IsDisposed || Disposing) { }
    }

    private async Task RunGuardedAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Failure = error;
            if (!IsDisposed && !Disposing) Close();
        }
    }

    private async Task InitializeAsync()
    {
        string assets = Path.Combine(AppContext.BaseDirectory, "designer");
        if (!File.Exists(Path.Combine(assets, "index.html")) ||
            !File.Exists(Path.Combine(assets, "_framework", "blazor.boot.json")))
            throw new DirectoryNotFoundException("产品设计器资源不完整：部署时须包含产品输出的designer目录。");
        var input = await _report.GetInteractiveDesignerInputAsync(message => Task.FromResult(
            MessageBox.Show(this, message, "预览数据超出上限", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes), _lifetime.Token);
        if (input is null) { Close(); return; }
        WebView2Runtime.ConfigureLoader();
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FunnyArts", "ArtsReport", "WinForms"));
        _lifetime.Token.ThrowIfCancellationRequested();
        await _browser.EnsureCoreWebView2Async(environment);
        _lifetime.Token.ThrowIfCancellationRequested();
        var core = _browser.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping("artsreport.example", assets, CoreWebView2HostResourceAccessKind.DenyCors);
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        bool navigationStarted = false;
        core.NavigationStarting += (_, e) =>
        {
            // 页面已载入后不允许刷新/跳转，避免绕过原生未保存关闭保护。
            e.Cancel = navigationStarted || e.Uri != Origin + "/index.html";
            if (!e.Cancel) navigationStarted = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        TaskCompletionSource loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Navigated(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess) loaded.TrySetResult();
            else loaded.TrySetException(new InvalidOperationException($"设计器导航失败：{e.WebErrorStatus}"));
        }
        core.NavigationCompleted += Navigated;
        try
        {
            core.Navigate(Origin + "/index.html");
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(120), _lifetime.Token);
        }
        finally { core.NavigationCompleted -= Navigated; }
        // 显式样本或完整的自动快照随模板一起发送。用户选择仅编辑时不传入业务行。
        string open = input.PreviewDataContent is null
            ? $"open({DesignerBridgeProtocol.EncodeString(input.TemplateContent)}, 'report.artsreport.json')"
            : $"openWithPreviewData({DesignerBridgeProtocol.EncodeString(input.TemplateContent)}, 'report.artsreport.json', {DesignerBridgeProtocol.EncodeString(input.PreviewDataContent)})";
        var opened = await CallBridgeAsync($"await window.artsReportHost.ready; return await window.artsReportHost.{open};");
        if (opened.ValueKind != JsonValueKind.True) throw new InvalidOperationException("设计器未接受本次模板，不能继续应用其他文档。");
        core.WebMessageReceived += ReceiveSave;
        await CallBridgeAsync($"await window.artsReportHost.enableWebViewSaving('{_saveSession}'); return true;");
        _lifetime.Token.ThrowIfCancellationRequested();
        _ready = true;
        _status.Text = "保存将写入原模板文件；新模板保存到程序目录 ReportTemp。";
    }

    private void ReceiveSave(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!_ready || _allowClose || _lifetime.IsCancellationRequested) return;
        try
        {
            var request = DesignerBridgeProtocol.ReadSave(e.Source, e.WebMessageAsJson, _saveSession);
            if (request is not null)
            {
                if (_saveInProgress || !_saveIds.Add(request.Id)) return;
                // 同步先置忙；系统另存对话框有嵌套消息循环，不能等异步Task赋值后才保护重入。
                _saveInProgress = true;
                _saving = SaveRequestAsync(request);
                return;
            }
            var dbRequest = DesignerBridgeProtocol.ReadDatabase(e.Source, e.WebMessageAsJson, _saveSession);
            if (dbRequest is not null && _saveIds.Add(dbRequest.Id))
            {
                _ = ExecuteDatabaseRequestAsync(dbRequest);
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        { _status.Text = "拒绝无效设计消息：" + error.Message; }
    }

    private async Task ExecuteDatabaseRequestAsync(DesignerDatabaseRequest request)
    {
        string? responseJson = null;
        string? failure = null;
        try
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            responseJson = await _report.ExecuteDatabaseActionAsync(request.Action, request.PayloadJson, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
        catch (Exception error) { failure = error.Message; }
        try
        {
            if (!_lifetime.IsCancellationRequested && !IsDisposed)
                await _browser.CoreWebView2.ExecuteScriptAsync($"window.artsReportHost.finishDatabase('{_saveSession}','{request.Id}',{DesignerBridgeProtocol.EncodeString(responseJson)},{DesignerBridgeProtocol.EncodeString(failure)});");
        }
        catch (Exception error)
        {
            if (!_lifetime.IsCancellationRequested && !IsDisposed)
                _status.Text = "数据库操作结果回传失败：" + error.Message;
        }
    }

    private async Task SaveRequestAsync(DesignerSaveRequest request)
    {
        string status = "cancelled";
        string? failure = null;
        string? filePath=null;
        try
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            if (request.Copy)
            {
                // 副本使用临时报表；失败或取消不替换调用方Report，也不授予网页任意路径写入能力。
                using Integration.Report copy = new();
                await copy.LoadContentAsync(request.Content, "report.artsreport.json", _lifetime.Token);
                using SaveFileDialog dialog = new() { Filter = "JSON模板|*.artsreport.json|XML模板|*.artsreport.xml|FRX模板|*.frx", FileName = "report.artsreport.json", OverwritePrompt = true };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _lifetime.Token.ThrowIfCancellationRequested();
                    await copy.SaveAsync(dialog.FileName, _lifetime.Token);filePath=dialog.FileName;
                    status = "copied";
                }
            }
            else
            {
                filePath=await _report.SaveDesignerContentAsync(request.Content, _lifetime.Token);
                status = "saved";
            }
            _status.Text = status switch { "saved" => "模板已保存："+filePath, "copied" => "本地副本已保存，当前报表提交状态保持不变。", _ => "已取消另存副本。" };
        }
        catch (Exception error)
        {
            failure = error.Message;
            if (!IsDisposed) _status.Text = "保存未完成：" + failure + "；编辑内容保留，可重试。";
        }
        try
        {
            if (!_lifetime.IsCancellationRequested)
                await _browser.CoreWebView2.ExecuteScriptAsync($"window.artsReportHost.finishSave('{_saveSession}','{request.Id}',{DesignerBridgeProtocol.EncodeString(status)},{DesignerBridgeProtocol.EncodeString(failure)},{DesignerBridgeProtocol.EncodeString(filePath)});");
        }
        catch (Exception error)
        {
            if (!_lifetime.IsCancellationRequested && !IsDisposed)
                _status.Text = "保存结果回传失败，请核对当前报表后重试：" + error.Message;
        }
        finally { _saveInProgress = false; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_allowClose || !_ready || _lifetime.IsCancellationRequested) { base.OnFormClosing(e); return; }
        e.Cancel = true;
        if (!_closeInProgress && !_saveInProgress)
        {
            _closeInProgress = true;
            _closeCheck = CheckCloseAsync();
        }
        base.OnFormClosing(e);
    }

    private async Task CheckCloseAsync()
    {
        try
        {
            bool dirty = (await CallBridgeAsync("return await window.artsReportHost.hasChanges();")).GetBoolean();
            if (dirty)
            {
                var answer = MessageBox.Show(this, "当前设计尚未保存到文件。是否保存后关闭？\n选择“否”只放弃本次未保存修改，不撤销此前已写入文件的内容。", "未保存的设计", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.Yes && (await CallBridgeAsync("return await window.artsReportHost.requestSave();")).ValueKind != JsonValueKind.True)
                { _status.Text = "保存未完成，保留设计窗口供重试。"; return; }
            }
            _allowClose = true;
            // 与当前FormClosing回调分离，避免同步完成时递归Close导致原回调覆盖关闭结果。
            BeginInvoke((Action)Close);
        }
        catch (Exception error)
        {
            if (!_lifetime.IsCancellationRequested && !IsDisposed) _status.Text = "暂未关闭设计器：" + error.Message;
        }
        finally { _closeInProgress = false; }
    }

    // ExecuteScript不等待Promise，必须以本次随机编号的消息确认真实异步结果。
    private async Task<JsonElement> CallBridgeAsync(string body)
    {
        _lifetime.Token.ThrowIfCancellationRequested();
        string id = Guid.NewGuid().ToString("N");
        var core = _browser.CoreWebView2;
        TaskCompletionSource<JsonElement> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var result = DesignerBridgeProtocol.ReadResult(e.Source, e.WebMessageAsJson, id);
                if (result.HasValue) completion.TrySetResult(result.Value);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            { completion.TrySetException(error); }
        }
        core.WebMessageReceived += Receive;
        try
        {
            string script = "(async()=>{try{const value=await(async()=>{" + body + "})();chrome.webview.postMessage({id:'" + id + "',value:value??null});}catch(e){chrome.webview.postMessage({id:'" + id + "',error:String(e)});}})();";
            await core.ExecuteScriptAsync(script);
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(120), _lifetime.Token);
        }
        finally { core.WebMessageReceived -= Receive; }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // 先取消异步操作；WebView在Completion结束之后才由using释放，避免回调访问已释放控件。
        _lifetime.Cancel();
        if (_browser.CoreWebView2 is { } core) core.WebMessageReceived -= ReceiveSave;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _lifetime.Dispose();
        base.Dispose(disposing);
    }
}

using ArtsReport.Avalonia.Hosting;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ArtsReport.Desktop.Runtime.Designer;
namespace ArtsReport.Avalonia.Views;
internal partial class DesignerWindow:Window
{
    private readonly Integration.Report? _report;
    private readonly Action _saved=()=>{};
    private CancellationTokenSource _windowLifetime=new();
    private CancellationToken _token=>_windowLifetime.Token;
    private DesignerController? _controller;
    private LocalDesignerServer? _server;
    private Task _initializing=Task.CompletedTask,_closing=Task.CompletedTask;
    private bool _closed,_allowClose,_checking;
    internal Exception? Failure{get;private set;}
    internal Task Completion=>Task.WhenAll(_initializing,_closing,_controller?.PendingSave??Task.CompletedTask);
    /// <summary>加载编译后的布局，在打开和关闭事件触发前绑定当前窗口的 WebView 与状态栏。</summary>
    public DesignerWindow()
    {
        InitializeComponent();
        Icon ??= WindowIconProvider.DefaultIcon;
    }
    internal DesignerWindow(Integration.Report report,Action saved,CancellationToken token):this()
    { _report=report;_saved=saved;_windowLifetime.Dispose();_windowLifetime=CancellationTokenSource.CreateLinkedTokenSource(token);Opened+=(_,_)=>_initializing=InitializeAsync(); }
    /// <summary>仅在设计窗口仍打开时更新本次会话的提示。</summary>
    /// <param name="value">设计器反馈的操作状态。</param>
    private void SetStatus(string value)
    {
        if (!_closed) Status.Text = value;
    }
    /// <summary>原生宿主常安装在只读目录。按当前用户和宿主隔离浏览器数据，允许应用显式指定绝对路径。</summary>
    internal void ConfigureNativeWebView()
    {
        if (!OperatingSystem.IsWindows()) return;
        string? folder = Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            string host = Path.GetFileName(Environment.ProcessPath) ?? "NativeHost";
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ArtsReport", "WebView2", host);
        }
        Directory.CreateDirectory(folder);
        Browser.EnvironmentRequested += (_, args) =>
        {
            if (args is global::Avalonia.Platform.WindowsWebView2EnvironmentRequestedEventArgs windows)
                windows.UserDataFolder = folder;
        };
    }

    private async Task InitializeAsync()
    {
        try
        {
            _server=await LocalDesignerServer.StartAsync(_token);
            _token.ThrowIfCancellationRequested();
            string origin=_server.Address.GetLeftPart(UriPartial.Authority);
            _controller=new(_report!,origin,"message=>invokeCSharpAction(JSON.stringify(message))",async script=>{await Browser.InvokeScript(script);},ChooseCopyAsync,SetStatus,_saved,_token);
            TaskCompletionSource loaded=new(TaskCreationOptions.RunContinuationsAsynchronously);
            bool navigated=false;
            Browser.NavigationStarted+=(_,e)=>{e.Cancel=navigated||e.Request!=_server.Address;if(!e.Cancel)navigated=true;};
            Browser.NewWindowRequested+=(_,e)=>e.Handled=true;
            Browser.WebMessageReceived+=Receive;
            void Navigated(object? sender,WebViewNavigationCompletedEventArgs e)
            {if(e.IsSuccess)loaded.TrySetResult();else loaded.TrySetException(new InvalidOperationException("设计器导航失败。"));}
            Browser.NavigationCompleted+=Navigated;
            try{Browser.Source=_server.Address;await loaded.Task.WaitAsync(TimeSpan.FromSeconds(120),_token);}
            finally{Browser.NavigationCompleted-=Navigated;}
            if (!await _controller.OpenAsync(message => new SchemaOnlyConfirmation { DataContext = message }.ShowDialog<bool>(this)))
            {
                _allowClose = true;
                if (!_closed) Close();
            }
        }
        catch(OperationCanceledException)when(_token.IsCancellationRequested||_closed){ }
        catch(Exception error){Failure=error;_allowClose=true;if(!_closed)Close();}
    }
    private void Receive(object? sender,WebMessageReceivedEventArgs e)
    {
        if(_closed||_controller is null||_server is null||e.Body is null)return;
        _controller.Receive(Browser.Source?.AbsoluteUri??"",e.Body);
    }
    private async Task<string?> ChooseCopyAsync()
    {
        using var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{SuggestedFileName="report.artsreport.json",FileTypeChoices=[new("JSON模板"){Patterns=["*.artsreport.json"]},new("XML模板"){Patterns=["*.artsreport.xml"]},new("FRX模板"){Patterns=["*.frx"]}]});
        if(file is null)return null;
        return file.TryGetLocalPath()??throw new InvalidOperationException("请选择本地模板文件位置。");
    }
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if(!_allowClose&&!_token.IsCancellationRequested&&_controller is not null)
        {e.Cancel=true;if(!_checking){_checking=true;_closing=CheckCloseAsync();}}
        base.OnClosing(e);
    }
    private async Task CheckCloseAsync()
    {
        try{if(await _controller!.CanCloseAsync(()=>CloseConfirmation.AskAsync(this))){_allowClose=true;Dispatcher.UIThread.Post(Close);}}
        catch(OperationCanceledException)when(_token.IsCancellationRequested||_closed){ }
        catch(Exception error){SetStatus("暂未关闭："+error.Message);}
        finally{_checking=false;}
    }
    internal void RequestCancellation()=>Dispatcher.UIThread.Post(()=>{if(!_closed){_controller?.Cancel();_allowClose=true;Close();}});
    protected override void OnClosed(EventArgs e){_closed=true;_windowLifetime.Cancel();_controller?.Cancel();Browser.WebMessageReceived-=Receive;base.OnClosed(e);}
    internal async Task DisposeSessionAsync()
    {
        _controller?.Cancel();await Completion;
        try { if(_controller is not null)Browser.Stop();Content=null; }
        finally { _controller?.Dispose();if(_server is not null)await _server.DisposeAsync();_windowLifetime.Dispose(); }
    }
}

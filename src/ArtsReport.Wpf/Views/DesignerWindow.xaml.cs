using System.ComponentModel;
using System.IO;
using System.Windows;
using ArtsReport.Desktop.Runtime.Designer;
using ArtsReport.Desktop.Shared.Designer;
using ArtsReport.Scripting.DisplayRules;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
namespace ArtsReport.Wpf.Views;
internal partial class DesignerWindow : Window, IDisposable
{
    private const string Origin="https://artsreport.example";
    private readonly DesignerController _controller;
    private Task _initializing=Task.CompletedTask,_closing=Task.CompletedTask;
    private bool _closed,_allowClose,_checking;
    internal Exception? Failure {get;private set;}
    internal Task Completion=>Task.WhenAll(_initializing,_closing,_controller.PendingSave);
    internal DesignerWindow(Integration.Report report,Action saved,CancellationToken token,NativePageNumberFormats? pageNumbers=null)
    {
        InitializeComponent();
        Icon ??= WindowIconProvider.DefaultIcon;
        _controller=new(report,Origin,"message=>chrome.webview.postMessage(message)",ExecuteAsync,ChooseCopyAsync,SetStatus,saved,token,pageNumbers);
        Loaded+=(_,_)=>_initializing=InitializeGuardedAsync();
    }
    private void SetStatus(string value) { if(!_closed) Status.Text=value; }
    private async Task ExecuteAsync(string script) { await Browser.ExecuteScriptAsync(script); }
    private Task<string?> ChooseCopyAsync()
    {
        SaveFileDialog dialog=new(){Filter="JSON模板|*.artsreport.json|XML模板|*.artsreport.xml|FRX模板|*.frx",FileName="report.artsreport.json",OverwritePrompt=true};
        return Task.FromResult(dialog.ShowDialog(this)==true?dialog.FileName:null);
    }
    private async Task InitializeGuardedAsync()
    {
        try
        {
            string assets=Path.Combine(AppContext.BaseDirectory,"designer");
            if(!File.Exists(Path.Combine(assets,"_framework","blazor.boot.json"))) throw new DirectoryNotFoundException("产品designer资源不完整，请完整部署产品输出。");
            WebView2Runtime.ConfigureLoader();
            string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FunnyArts","ArtsReport","Wpf",typeof(Report).Assembly.ManifestModule.ModuleVersionId.ToString("N"));
            var environment=await CoreWebView2Environment.CreateAsync(userDataFolder:profile);
            _controller.Token.ThrowIfCancellationRequested(); await Browser.EnsureCoreWebView2Async(environment);
            _controller.Token.ThrowIfCancellationRequested();
            var core=Browser.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping("artsreport.example",assets,CoreWebView2HostResourceAccessKind.DenyCors);
            core.Settings.AreHostObjectsAllowed=false; core.Settings.AreDevToolsEnabled=false; core.Settings.AreDefaultContextMenusEnabled=false;
            bool navigated=false;
            core.NavigationStarting+=(_,e)=>{e.Cancel=navigated||e.Uri!=Origin+"/index.html";if(!e.Cancel)navigated=true;};
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            core.WebMessageReceived+=Receive;
            TaskCompletionSource loaded=new(TaskCreationOptions.RunContinuationsAsynchronously);
            void Navigated(object? sender,CoreWebView2NavigationCompletedEventArgs e)
            { if(e.IsSuccess)loaded.TrySetResult();else loaded.TrySetException(new InvalidOperationException("设计器导航失败："+e.WebErrorStatus)); }
            core.NavigationCompleted+=Navigated;
            try { core.Navigate(Origin+"/index.html");await loaded.Task.WaitAsync(TimeSpan.FromSeconds(120),_controller.Token); }
            finally { core.NavigationCompleted-=Navigated; }
            if (!await _controller.OpenAsync(message => Task.FromResult(MessageBox.Show(this, message,
                "预览数据超出上限", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)))
            {
                _allowClose = true;
                if (!_closed) Close();
            }
        }
        catch(OperationCanceledException) when(_controller.Token.IsCancellationRequested) { }
        catch(Exception error) { Failure=error;_allowClose=true;if(!_closed)Close(); }
    }
    private void Receive(object? sender,CoreWebView2WebMessageReceivedEventArgs e)=>_controller.Receive(e.Source,e.WebMessageAsJson);
    protected override void OnClosing(CancelEventArgs e)
    {
        if(!_allowClose&&!_controller.Token.IsCancellationRequested)
        {
            e.Cancel=true;
            if(!_checking){_checking=true;_closing=CheckCloseAsync();}
        }
        base.OnClosing(e);
    }
    private async Task CheckCloseAsync()
    {
        try
        {
            if(await _controller.CanCloseAsync(()=>Task.FromResult(MessageBox.Show(this,"设计尚未保存到文件，是否保存后关闭？\n放弃只丢弃最后一次保存后的修改。","未保存的设计",MessageBoxButton.YesNoCancel,MessageBoxImage.Question) switch
                {MessageBoxResult.Yes=>CloseChoice.Save,MessageBoxResult.No=>CloseChoice.Discard,_=>CloseChoice.Cancel})))
            { _allowClose=true;_=Dispatcher.BeginInvoke(new Action(Close)); }
        }
        catch(OperationCanceledException) when(_controller.Token.IsCancellationRequested) { }
        catch(Exception error){SetStatus("暂未关闭："+error.Message);}
        finally{_checking=false;}
    }
    internal void RequestCancellation(){if(!_closed&&!Dispatcher.HasShutdownStarted)_=Dispatcher.BeginInvoke(new Action(()=>{_controller.Cancel();_allowClose=true;Close();}));}
    protected override void OnClosed(EventArgs e){_closed=true;_controller.Cancel();if(Browser.CoreWebView2 is{}core)core.WebMessageReceived-=Receive;base.OnClosed(e);}
    public void Dispose(){Browser.Dispose();_controller.Dispose();}
}

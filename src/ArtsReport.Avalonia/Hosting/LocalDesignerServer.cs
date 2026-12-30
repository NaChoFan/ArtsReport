using System.Net;
using System.Net.Sockets;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>仅随设计窗口存活的本机静态文件服务。无模板、脚本执行、数据库或打印接口。</summary>
internal sealed class LocalDesignerServer : IAsyncDisposable
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly DesignerAssets _assets;
    private readonly Task _completion;

    /// <summary>供当前 WebView 导航并校验来源的 IPv4 回环地址，端口由操作系统分配。</summary>
    internal Uri Address { get; }

    /// <summary>先检查资源，再绑定独立端口。限制并发连接，避免在 x86 宿主中同时解压过多模块。</summary>
    /// <param name="root">设计器资源的绝对目录。</param>
    private LocalDesignerServer(string root)
    {
        try
        {
            _assets = new DesignerAssets(root, _shutdown.Token);
            _listener.Start(64);
            Address = new Uri($"http://{_listener.LocalEndpoint}/index.html");
            _completion = Task.WhenAll(Enumerable.Range(0, 12).Select(_ => ServeAsync(_shutdown.Token)));
        }
        catch
        {
            _listener.Stop();
            _shutdown.Dispose();
            throw;
        }
    }

    /// <summary>在后台准备当前窗口的静态资源及本地连接，创建前允许取消。</summary>
    /// <param name="token">设计器启动的取消信号，成功后由窗口负责释放服务。</param>
    /// <returns>已可接收请求的只读服务。</returns>
    internal static Task<LocalDesignerServer> StartAsync(CancellationToken token) =>
        Task.Run(() => new LocalDesignerServer(Path.Combine(AppContext.BaseDirectory, "designer")), token);

    /// <summary>每个连接只处理一个有界的静态请求，客户端断开或超时后继续接收下一个请求。</summary>
    /// <param name="stopping">窗口关闭时停止接收并中断未完成的 I/O。</param>
    /// <returns>服务关闭且本工作循环不再占用连接时完成。</returns>
    private async Task ServeAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync(stopping).ConfigureAwait(false);
                using var request = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                request.CancelAfter(TimeSpan.FromSeconds(20));
                await DesignerHttp.ServeAsync(client.GetStream(), Address.Authority, _assets, request.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { /* 单次请求超时或窗口关闭。 */ }
            catch (ObjectDisposedException) when (stopping.IsCancellationRequested) { break; }
            catch (SocketException) when (stopping.IsCancellationRequested) { break; }
            catch (IOException) { /* 资源读取失败或浏览器取消加载，只关闭当前连接。 */ }
            catch (SocketException) { /* 请求建立前对端断开，等待后续连接。 */ }
        }
    }

    /// <summary>先停止接收，再等待全部在途读取结束，避免关窗后残留监听或文件句柄。</summary>
    /// <returns>当前窗口的服务全部退出时完成。</returns>
    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        _listener.Stop();
        try { await _completion.ConfigureAwait(false); }
        finally { _shutdown.Dispose(); }
    }
}

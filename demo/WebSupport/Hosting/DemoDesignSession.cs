using Demo.WebSupport.Models;


using ArtsReport.Integration;

namespace Demo.WebSupport.Hosting;

/// <summary>仅在 Design 调用期间启动回环服务，接收显式应用的设计结果。</summary>
public sealed class DemoDesignSession : IAsyncDisposable
{
    private readonly DemoHost _host;
    private readonly string _id;
    private readonly Task<DemoTemplate> _result;
    private DemoDesignSession(DemoHost host, string id, Task<DemoTemplate> result)
    { _host = host; _id = id; _result = result; }
    /// <summary>本次设计会话地址，包含不可猜测的实例标识。</summary>
    public Uri Address => new(_host.Address, $"design-session.html?session={_id}");
    /// <summary>用户点击应用后成功完成；未应用即释放会话时取消等待，关闭不会保存。</summary>
    public Task Completion => _result;
    /// <summary>生成当前模板快照，设计器与原生报表不共享可变模型。</summary>
    public static async Task<DemoDesignSession> StartAsync(Report report, CancellationToken cancellationToken = default)
    {
        DemoTemplate template = new() { Content = await report.SaveContentAsync("report.artsreport.json", cancellationToken) };
        DemoHost host = await DemoHost.StartDesignAsync(cancellationToken);
        (string id, Task<DemoTemplate> result) = host.AddDesignSession(template,report.FileName);
        return new DemoDesignSession(host, id, result);
    }
    /// <summary>只在用户显式应用后替换原生报表模板，保留注册数据和参数。</summary>
    public async Task ApplyAsync(Report report, CancellationToken cancellationToken = default)
    {
        if (!_result.IsCompletedSuccessfully) return;
        DemoTemplate template = await _result;
        await report.LoadContentAsync(template.Content, template.FileName, cancellationToken);
        report.FileName=template.SavedPath;
    }
    /// <summary>关闭本会话服务，取消尚未收到结果的Completion；已接受的结果不被覆盖。</summary>
    public ValueTask DisposeAsync() => _host.DisposeAsync();
}

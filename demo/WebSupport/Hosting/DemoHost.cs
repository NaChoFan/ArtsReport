using Demo.WebSupport.Models;
using System.Collections.Concurrent;
using ArtsReport.Integration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;

namespace Demo.WebSupport.Hosting;

/// <summary>仅承载桌面 WASM 设计会话；不包含业务、渲染或设备端点。</summary>
public sealed class DemoHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, (DemoTemplate Template, TaskCompletionSource<DemoTemplate> Result, string Path, SemaphoreSlim Gate)> _sessions = new();
    private DemoHost(WebApplication app) => _app = app;
    /// <summary>本次设计窗口使用的回环地址。</summary>
    public Uri Address => new(_app.Urls.Single());

    internal (string Id, Task<DemoTemplate> Result) AddDesignSession(DemoTemplate template,string? filePath=null)
    {
        string id = Guid.NewGuid().ToString("N");
        TaskCompletionSource<DemoTemplate> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _sessions[id] = (template, completion, filePath??Path.Combine(AppContext.BaseDirectory,"ReportTemp",id+".artsreport.json"),new SemaphoreSlim(1,1));
        return (id, completion.Task);
    }

    internal static Task<DemoHost> StartDesignAsync(CancellationToken token) => StartAsync(0, token);

    /// <summary>按需启动设计资源服务，0 由系统分配端口；普通 DLL 调用不需要此服务。</summary>
    public static async Task<DemoHost> StartAsync(int port = 0, CancellationToken cancellationToken = default)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 2 * 1024 * 1024);
        WebApplication app = builder.Build();
        DemoHost host = new(app);
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (context.Request.Method == "POST" && context.Request.Headers["X-ArtsReport-Demo"] != "1")
            { context.Response.StatusCode = 403; return; }
            try { await next(context); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { error = error.Message });
            }
        });
        DemoDesignerAssets.Map(app);
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "wwwroot")) });
        app.MapGet("/api/design-sessions/{id}", (string id) => host._sessions.TryGetValue(id, out var session)
            ? Results.Json(session.Template) : Results.NotFound());
        app.MapPost("/api/design-sessions/{id}", async (string id, DemoTemplate template, CancellationToken token) =>
        {
            if (!host._sessions.TryGetValue(id, out var session)) return Results.NotFound();
            await session.Gate.WaitAsync(token);
            try
            {
                if(session.Result.Task.IsCompleted)return Results.Conflict();
                using Report validation = new();
                await validation.LoadContentAsync(template.Content, template.FileName, token);
                Directory.CreateDirectory(Path.GetDirectoryName(session.Path)!);
                // 先把模板原子写入服务端文件，成功回执不能早于文件提交。
                await validation.SaveAsync(session.Path,token);
                template.SavedPath=session.Path;
                return session.Result.TrySetResult(template) ? Results.Ok() : Results.Conflict();
            }
            finally {session.Gate.Release();}
        });
        try { await app.StartAsync(cancellationToken); return host; }
        catch { await app.DisposeAsync(); throw; }
    }

    /// <summary>关闭设计监听并结束未应用的等待；已经接收的结果仍可由调用方消费。</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var session in _sessions.Values) session.Result.TrySetCanceled();
        _sessions.Clear();
        try { await _app.StopAsync(); }
        finally { await _app.DisposeAsync(); }
    }
}

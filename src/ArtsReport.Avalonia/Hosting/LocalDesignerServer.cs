using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
namespace ArtsReport.Avalonia.Hosting;

// 生命周期属于产品设计窗口，只暴露只读WASM静态资源，不提供业务或打印HTTP端点。
internal sealed class LocalDesignerServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly PhysicalFileProvider _files;
    internal Uri Address=>new(new Uri(_app.Urls.Single()),"index.html");
    private LocalDesignerServer(WebApplication app,PhysicalFileProvider files){_app=app;_files=files;}
    internal static async Task<LocalDesignerServer> StartAsync(CancellationToken token)
    {
        string root=Path.Combine(AppContext.BaseDirectory,"designer");
        if(!File.Exists(Path.Combine(root,"_framework","blazor.boot.json")))throw new DirectoryNotFoundException("产品designer目录不完整。");
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ContentRootPath=AppContext.BaseDirectory,Args=[]});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app=builder.Build();PhysicalFileProvider files=new(root);
        var types=new FileExtensionContentTypeProvider();types.Mappings[".wasm"]="application/wasm";types.Mappings[".dat"]="application/octet-stream";types.Mappings[".pdb"]="application/octet-stream";
        app.Use(async(context,next)=>{context.Response.Headers.CacheControl="no-store";if(context.Request.Method!="GET"&&context.Request.Method!="HEAD"){context.Response.StatusCode=405;return;}await next(context);});
        app.UseDefaultFiles(new DefaultFilesOptions{FileProvider=files});app.UseStaticFiles(new StaticFileOptions{FileProvider=files,ContentTypeProvider=types});
        try{await app.StartAsync(token);return new(app,files);}
        catch{files.Dispose();await app.DisposeAsync();throw;}
    }
    public async ValueTask DisposeAsync(){try{await _app.StopAsync();}finally{await _app.DisposeAsync();_files.Dispose();}}
}

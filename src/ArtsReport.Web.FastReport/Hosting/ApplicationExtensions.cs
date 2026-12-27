using System.Text.Encodings.Web;
using ArtsReport.Web.Designer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Builder;

/// <summary>在调用方现有站点挂载产品自有资源，不映射业务路由。</summary>
public static class ApplicationExtensions
{
    /// <summary>挂载同源 WASM 资源与设计会话，支持部署到现有 PathBase 下。</summary>
    public static IApplicationBuilder UseFastReport(this IApplicationBuilder app)
    {
        var sessions = app.ApplicationServices.GetRequiredService<DesignSessions>();
        var root = Path.Combine(AppContext.BaseDirectory, "ArtsReport", "designer");
        var provider = new PhysicalFileProvider(root);
        app.ApplicationServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopped.Register(provider.Dispose);
        var assembly = typeof(ApplicationExtensions).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(name => name.EndsWith(".session.js", StringComparison.Ordinal)))!;
        using var reader = new StreamReader(stream);
        string script = reader.ReadToEnd();
        string index = File.ReadAllText(Path.Combine(root, "index.html"))
            // 旧宿主可能把 206 分段响应改写为错误信封，嵌入入口统一使用 Blazor 完整资源加载。
            .Replace("window.artsReportStartBlazor();", "Blazor.start();", StringComparison.Ordinal)
            .Replace("</body>", "<script src=\"session.js\"></script></body>", StringComparison.Ordinal);
        var mime = new FileExtensionContentTypeProvider();
        // 部分旧 MVC 应用会把所有 application/json 包成业务信封，破坏 Blazor 启动清单。
        mime.Mappings[".json"] = "application/octet-stream";
        mime.Mappings[".wasm"] = "application/wasm";
        mime.Mappings[".dat"] = "application/octet-stream";
        mime.Mappings[".blat"] = "application/octet-stream";
        app.Map(sessions.MountPath, branch =>
        {
            branch.Use(async (context, next) =>
            {
                var path = context.Request.Path;
                if (path == "/session") { await sessions.HandleAsync(context); return; }
                if (path == "/index.html" || path == "/session.js")
                {
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.ContentType = path == "/session.js" ? "text/javascript; charset=utf-8" : "text/html; charset=utf-8";
                    string prefix = HtmlEncoder.Default.Encode(context.Request.PathBase.ToUriComponent() + "/");
                    await context.Response.WriteAsync(path == "/session.js" ? script : index.Replace("<base href=\"/\"", $"<base href=\"{prefix}\""));
                    return;
                }
                await next();
            });
            branch.UseStaticFiles(new StaticFileOptions { FileProvider = provider, ContentTypeProvider = mime });
        });
        return app;
    }
}

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace Demo.WebSupport.Hosting;

/// <summary>供 Web 演示台与独立设计会话在各自宿主中挂载随包部署的 WASM 设计器。</summary>
internal static class DemoDesignerAssets
{
    /// <summary>将应用输出中的设计器映射到 /designer/，资源不完整时只停用设计入口。</summary>
    /// <param name="app">正在配置请求管道的演示宿主。</param>
    public static void Map(WebApplication app)
    {
        // 只接受当前应用随包部署的资源，防止开发机上的旧构建掩盖安装或发布遗漏。
        string directory = Path.Combine(AppContext.BaseDirectory, "designer");
        if (!File.Exists(Path.Combine(directory, "index.html")) ||
            !File.Exists(Path.Combine(directory, "_framework", "blazor.boot.json")))
        {
            app.MapGet("/designer/{**path}", () => Results.Problem(
                "设计器资源不完整，请检查 ArtsReport.Designer.Assets 包及应用输出中的 designer 目录。",
                statusCode: StatusCodes.Status503ServiceUnavailable));
            return;
        }
        PhysicalFileProvider provider = new(directory);
        app.Lifetime.ApplicationStopped.Register(provider.Dispose);
        FileExtensionContentTypeProvider types = new();
        types.Mappings[".wasm"] = "application/wasm";
        types.Mappings[".dat"] = "application/octet-stream";
        types.Mappings[".pdb"] = "application/octet-stream";
        app.Map("/designer", branch =>
        {
            // 设计器入口的 base 指向独立前缀，运行时和脚本不会覆盖 demo 首页。
            branch.Use(async (context, next) =>
            {
                if (context.Request.Path == "/" || context.Request.Path == "/index.html" || !context.Request.Path.HasValue)
                {
                    using StreamReader reader = new(provider.GetFileInfo("index.html").CreateReadStream());
                    string html = (await reader.ReadToEndAsync(context.RequestAborted)).Replace("<base href=\"/\"", "<base href=\"/designer/\"", StringComparison.Ordinal);
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync(html, context.RequestAborted);
                    return;
                }
                await next(context);
            });
            branch.UseStaticFiles(new StaticFileOptions { FileProvider = provider, ContentTypeProvider = types });
            branch.Run(context => { context.Response.StatusCode = 404; return Task.CompletedTask; });
        });
    }
}

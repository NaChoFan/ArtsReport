using System.Text.Encodings.Web;
using ArtsReport.AspNetCore.Designer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Builder;

/// <summary>在现有站点的独立路径下提供同源 WebAssembly 设计器和模板会话。</summary>
public static class ArtsReportApplicationBuilderExtensions
{
    /// <summary>挂载随包部署的设计器。应在 PathBase、身份认证等中间件之后，业务响应包装之前调用。</summary>
    /// <param name="app">已调用 AddArtsReport 注册服务的应用。</param>
    /// <param name="path">站内挂载路径，以斜线开头，不含站点的 PathBase 和结尾斜线。</param>
    /// <returns>原应用管道，可继续配置其他中间件。</returns>
    /// <exception cref="ArgumentNullException">应用或路径为空引用。</exception>
    /// <exception cref="ArgumentException">挂载路径无效或占用站点根目录。</exception>
    /// <exception cref="InvalidOperationException">服务未注册或当前应用已经挂载了设计器。</exception>
    /// <exception cref="IOException">部署目录中缺少设计器资源或资源无法读取。</exception>
    public static IApplicationBuilder MapArtsReport(this IApplicationBuilder app, string path = "/artsreport")
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(path);
        if (!path.StartsWith('/') || path.EndsWith('/') || path.Contains("//", StringComparison.Ordinal)
            || path.IndexOfAny(['?', '#', '\\']) >= 0 || path.Split('/').Any(segment => segment is "." or ".."))
        {
            throw new ArgumentException("请使用站内路径，如 /artsreport。", nameof(path));
        }

        var sessions = app.ApplicationServices.GetRequiredService<DesignerSessions>();
        var root = Path.Combine(AppContext.BaseDirectory, "designer");
        string index = File.ReadAllText(Path.Combine(root, "index.html"))
            .Replace("</body>", "<script src=\"session.js\"></script></body>", StringComparison.Ordinal);
        using var reader = new StreamReader(typeof(DesignerSessions).Assembly
            .GetManifestResourceStream("ArtsReport.AspNetCore.session.js")!);
        string script = reader.ReadToEnd();
        var mount = new PathString(path);
        sessions.Configure(mount);

        var provider = new PhysicalFileProvider(root);
        app.ApplicationServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopped.Register(provider.Dispose);
        var mime = new FileExtensionContentTypeProvider();
        mime.Mappings[".wasm"] = "application/wasm";
        mime.Mappings[".dat"] = "application/octet-stream";

        return app.Map(mount, branch =>
        {
            branch.Use(async (context, next) =>
            {
                var request = context.Request;
                var response = context.Response;
                response.Headers.XContentTypeOptions = "nosniff";
                if (request.Path == "/session")
                {
                    response.Headers.CacheControl = "no-store";
                    var result = await sessions.HandleAsync(context);
                    await result.ExecuteAsync(context);
                    return;
                }

                if (request.Path == "/index.html" || !request.Path.HasValue || request.Path == "/" || request.Path == "/session.js")
                {
                    if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
                    {
                        response.Headers.Allow = "GET, HEAD";
                        response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                        return;
                    }

                    bool isScript = request.Path == "/session.js";
                    response.Headers.CacheControl = "no-store";
                    response.Headers.ContentSecurityPolicy = "frame-ancestors 'self'";
                    response.Headers["Referrer-Policy"] = "no-referrer";
                    response.ContentType = isScript ? "text/javascript; charset=utf-8" : "text/html; charset=utf-8";
                    if (!HttpMethods.IsHead(request.Method))
                    {
                        // Map 将挂载路径追加到 PathBase，虚拟目录与网关前缀只拼接一次。
                        string prefix = HtmlEncoder.Default.Encode(request.PathBase.ToUriComponent() + "/");
                        await response.WriteAsync(isScript ? script : index.Replace("<base href=\"/\"",
                            $"<base href=\"{prefix}\"", StringComparison.Ordinal), context.RequestAborted);
                    }
                    return;
                }

                // 该分支仅提供设计器静态资源，避免站点的回退端点拦截框架资源及 Range 请求。
                context.SetEndpoint(null);
                await next(context);
            });
            branch.UseStaticFiles(new StaticFileOptions { FileProvider = provider, ContentTypeProvider = mime });
        });
    }
}

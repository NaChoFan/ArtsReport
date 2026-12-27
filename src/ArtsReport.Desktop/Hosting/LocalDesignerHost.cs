using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Net.Sockets;

namespace ArtsReport.Desktop.Hosting;

/// <summary>
/// 表示桌面端本地设计器宿主。
/// </summary>
public sealed class LocalDesignerHost : IAsyncDisposable
{
    private readonly IHost _host;

    private LocalDesignerHost(IHost host, Uri designerUri)
    {
        _host = host;
        DesignerUri = designerUri;
    }

    /// <summary>
    /// 获取设计器访问地址。
    /// </summary>
    public Uri DesignerUri { get; }

    /// <summary>
    /// 启动本地设计器宿主。
    /// </summary>
    /// <returns>本地设计器宿主。</returns>
    public static Task<LocalDesignerHost> StartAsync() => StartAsync(null);

    /// <summary>
    /// 使用指定的静态资源目录启动本地设计器宿主。
    /// 该重载供测试、二次集成和自定义发布目录使用；未指定时仍按桌面发布目录和源码开发目录自动解析。
    /// </summary>
    /// <param name="designerWebRootOverride">包含 index.html 的设计器静态资源目录；传入空值时自动解析。</param>
    /// <returns>本地设计器宿主。</returns>
    public static Task<LocalDesignerHost> StartAsync(string? designerWebRootOverride)
    {
        return StartCoreAsync(ResolveDesignerWebRoot(designerWebRootOverride));
    }

    /// <summary>
    /// 使用源码静态资源和独立 WebAssembly 构建目录启动组合宿主。
    /// 调试构建通常只在构建目录生成 <c>_framework</c>，入口、脚本和样式仍来自源码目录，
    /// 因而不能把任意一个目录单独当作完整站点。
    /// </summary>
    /// <param name="designerSourceRoot">包含 index.html、designer.js 和 css 的源码静态资源目录。</param>
    /// <param name="designerFrameworkRoot">包含 _framework 子目录的 WebAssembly 构建静态资源目录。</param>
    /// <returns>本地设计器宿主。</returns>
    public static Task<LocalDesignerHost> StartAsync(string designerSourceRoot, string designerFrameworkRoot)
    {
        string sourceRoot = Path.GetFullPath(designerSourceRoot);
        string frameworkRoot = Path.GetFullPath(designerFrameworkRoot);
        DesignerWebRoot webRoot = File.Exists(Path.Combine(sourceRoot, "index.html"))
            && Directory.Exists(Path.Combine(frameworkRoot, "_framework"))
                ? DesignerWebRoot.CreateComposite(sourceRoot, frameworkRoot)
                : DesignerWebRoot.CreateMissing($"{sourceRoot}; {frameworkRoot}");
        return StartCoreAsync(webRoot);
    }

    /// <summary>启动已经解析完成的静态资源集合，确保所有公开入口复用同一宿主管线。</summary>
    private static async Task<LocalDesignerHost> StartCoreAsync(DesignerWebRoot designerWebRoot)
    {
        int port = FindAvailablePort(17860, 10);
        Uri designerUri = new($"http://127.0.0.1:{port}/");

        IHost host = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(builder =>
            {
                builder.UseUrls(designerUri.ToString());
                builder.ConfigureServices(services =>
                {
                    // 桌面 WebView2 仍通过 HTTP 回环地址获取完整 WASM 运行时。对 WASM、ICU 和程序集
                    // 开启 Brotli/Gzip，可显著减少首次传输体积，并降低安全软件或代理中途终止大响应的概率。
                    services.AddResponseCompression(options =>
                    {
                        options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
                            ["application/wasm", "application/octet-stream"]);
                    });
                });
                builder.Configure(app =>
                {
                    app.UseResponseCompression();
                    app.Map("/health", healthApp =>
                    {
                        healthApp.Run(async context =>
                        {
                            context.Response.ContentType = "application/json; charset=utf-8";
                            await context.Response.WriteAsync($$"""
                                {"status":"ok","designerUri":"{{designerUri}}"}
                                """).ConfigureAwait(false);
                        });
                    });

                    if (designerWebRoot.Exists)
                    {
                        IFileProvider fileProvider = designerWebRoot.CreateFileProvider();
                        FileExtensionContentTypeProvider contentTypes = new();
                        // 桌面本地宿主不能依赖运行环境的默认映射：WASM、ICU 或 PDB 一旦未识别，
                        // 请求就会落入下方 SPA fallback 并返回 200 text/html，WebView 只会永久停在加载页。
                        contentTypes.Mappings[".wasm"] = "application/wasm";
                        contentTypes.Mappings[".dat"] = "application/octet-stream";
                        contentTypes.Mappings[".pdb"] = "application/octet-stream";
                        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
                        app.UseStaticFiles(new StaticFileOptions
                        {
                            FileProvider = fileProvider,
                            ContentTypeProvider = contentTypes,
                            OnPrepareResponse = context => ApplyDesignerCachePolicy(
                                context.Context.Request.Path,
                                context.Context.Response),
                        });
                    }

                    app.Run(async context =>
                    {
                        context.Response.ContentType = "text/html; charset=utf-8";
                        await context.Response.WriteAsync(CreateFallbackHtml(designerWebRoot.Description)).ConfigureAwait(false);
                    });
                });
            })
            .Build();

        await host.StartAsync().ConfigureAwait(false);

        return new LocalDesignerHost(host, designerUri);
    }

    /// <summary>
    /// 从指定端口开始查找可用端口。
    /// </summary>
    /// <param name="preferredPort">首选端口。</param>
    /// <param name="attempts">最大尝试次数。</param>
    /// <returns>可用端口。</returns>
    /// <exception cref="InvalidOperationException">没有找到可用端口时抛出。</exception>
    public static int FindAvailablePort(int preferredPort, int attempts)
    {
        for (int index = 0; index < attempts; index++)
        {
            int port = preferredPort + index;

            if (IsPortAvailable(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException($"本地设计器无法找到可用端口，已尝试 {preferredPort} 到 {preferredPort + attempts - 1}。");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync().ConfigureAwait(false);
        _host.Dispose();
    }

    private static DesignerWebRoot ResolveDesignerWebRoot(string? designerWebRootOverride)
    {
        if (!string.IsNullOrWhiteSpace(designerWebRootOverride))
        {
            string explicitRoot = Path.GetFullPath(designerWebRootOverride);
            return File.Exists(Path.Combine(explicitRoot, "index.html"))
                ? DesignerWebRoot.CreateSingle(explicitRoot)
                : DesignerWebRoot.CreateMissing(explicitRoot);
        }

        string publishWebRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");

        if (File.Exists(Path.Combine(publishWebRoot, "index.html")))
        {
            return DesignerWebRoot.CreateSingle(publishWebRoot);
        }

        string developmentFrameworkRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "ArtsReport.Designer.WebAssembly",
            "bin",
            "Debug",
            "net8.0",
            "wwwroot"));

        string developmentSourceRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "ArtsReport.Designer.WebAssembly",
            "wwwroot"));

        if (File.Exists(Path.Combine(developmentSourceRoot, "index.html")) && Directory.Exists(Path.Combine(developmentFrameworkRoot, "_framework")))
        {
            return DesignerWebRoot.CreateComposite(developmentSourceRoot, developmentFrameworkRoot);
        }

        return DesignerWebRoot.CreateMissing($"{publishWebRoot}; {developmentSourceRoot}; {developmentFrameworkRoot}");
    }

    private static bool IsPortAvailable(int port)
    {
        try
        {
            TcpListener listener = new(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>
    /// 对会随设计器迭代而变化的入口、脚本和全部 WebAssembly 运行资源禁用浏览器缓存。
    /// WebView2 会长期复用用户数据目录，而 .NET 的运行时文件名（例如 dotnet.native.wasm）本身
    /// 不带内容指纹；如果只刷新启动清单，旧 WASM 或程序集可能与新的 designer.js 混装，最终表现为
    /// 页面能够显示但 Pointer 回调无法进入当前 .NET 程序。本地宿主读取回环地址，禁用缓存不会产生
    /// 网络传输成本，因此这里优先保证同一次启动使用完整一致的资源集合。
    /// </summary>
    /// <param name="requestPath">当前静态资源请求路径。</param>
    /// <param name="response">当前 HTTP 响应。</param>
    private static void ApplyDesignerCachePolicy(PathString requestPath, HttpResponse response)
    {
        string path = requestPath.Value ?? string.Empty;
        if (!path.StartsWith("/_framework/", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("/", StringComparison.Ordinal)
            && !path.EndsWith("index.html", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("designer.js", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("app.css", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("classic-designer.css", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("template-files.js", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("host-bridge.js", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("text-measurement.js", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("raster-export.js", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("blazor.boot.json", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        response.Headers.Pragma = "no-cache";
        response.Headers.Expires = "0";
    }

    private static string CreateFallbackHtml(string webRoot)
    {
        return $$"""
            <!doctype html>
            <html lang="zh-CN">
            <head>
                <meta charset="utf-8">
                <title>ArtsReport · 报表设计器</title>
                <style>
                    body { margin:0; font-family:Arial,'Microsoft YaHei',sans-serif; background:#edf0f3; color:#1f2328; }
                    main { max-width:760px; margin:80px auto; background:#fff; padding:28px; border:1px solid #d0d7de; border-radius:8px; }
                    code { background:#f6f8fa; padding:2px 5px; border-radius:4px; }
                </style>
            </head>
            <body>
                <main>
                    <h1>设计器资源未找到</h1>
                    <p>请先构建 <code>ArtsReport.Designer.WebAssembly</code> 项目，或发布时将设计器 <code>wwwroot</code> 复制到桌面应用输出目录。</p>
                    <p>当前查找路径：<code>{{webRoot}}</code></p>
                </main>
            </body>
            </html>
            """;
    }
}

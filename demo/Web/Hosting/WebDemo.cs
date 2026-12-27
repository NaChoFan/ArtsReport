using Demo.Web.Endpoints;
using Demo.WebSupport.Hosting;

namespace Demo.Web;

/// <summary>
/// 构建并配置 ArtsReport Web 交互式演示台（ASP.NET Core 宿主），负责同源安全防护、静态资源与 WASM 设计器挂载。
/// </summary>
public static class WebDemo
{
    /// <summary>
    /// 构建可运行的 <see cref="WebApplication"/> 实例；构造过程不访问打印机或加载业务模板。
    /// </summary>
    /// <param name="args">命令行参数（可通过 <c>--urls</c> 覆盖默认监听地址）。</param>
    /// <returns>配置完成的 ASP.NET Core 应用实例。</returns>
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });

        if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
        {
            builder.WebHost.UseUrls("http://127.0.0.1:5188");
        }

        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 2 * 1024 * 1024);

        WebApplication app = builder.Build();

        // 统一安全与异常处理中间件：写操作必须携带本页同源自定义头，防止跨站请求触发保存或打印。
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";

            if (HttpMethods.IsPost(context.Request.Method)
                && context.Request.Headers["X-ArtsReport-Demo"] != "1")
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            try
            {
                await next(context);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = error.Message });
            }
        });

        app.UseDefaultFiles();
        app.UseStaticFiles();

        DemoDesignerAssets.Map(app);
        WebDemoEndpoints.Map(app);

        return app;
    }
}

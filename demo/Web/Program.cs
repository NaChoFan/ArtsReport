using System.Net;
using System.Text.Json;
using ArtsReport.AspNetCore;
using ArtsReport.Printing.Core;
using Demo.Web.Models;

namespace Demo.Web;

/// <summary>在本机提供报表设计器、HTML 预览和默认队列打印。</summary>
public static class Program
{
    /// <summary>启动本机 Web 示例。</summary>
    /// <param name="args">ASP.NET Core 启动参数。</param>
    public static void Main(string[] args) => Build(args).Run();

    /// <summary>注册报表服务，在站点子路径下提供设计器和示例页面。</summary>
    /// <param name="args">可通过 --urls 指定本机监听地址，通过 --PathBase 指定站点前缀。</param>
    /// <returns>已配置路由、尚未启动的本机应用。</returns>
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        if (builder.Configuration["urls"] is null)
            builder.WebHost.UseUrls("http://127.0.0.1:5188");
        builder.Services.AddArtsReport();

        var app = builder.Build();
        PathString prefix = new(builder.Configuration["PathBase"]?.TrimEnd('/'));
        if (prefix.HasValue)
            app.UsePathBase(prefix);
        app.Use((context, next) => CheckRequestAsync(context, next, prefix));
        app.UseRouting();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapArtsReport("/designer");
        foreach (string action in new[] { "design", "preview", "print" })
        {
            app.MapPost($"/api/{action}", (ReportTemplate template, CancellationToken token) =>
                ShowReportAsync(action, template, token));
        }
        return app;
    }

    /// <summary>设计、预览和打印共用同一份数据。设计器的 F5 自动使用这些明细。</summary>
    /// <param name="action">页面按钮对应的 design、preview 或 print。</param>
    /// <param name="template">用户选中的模板或当前草稿。文件名只用于格式识别和浏览器下载。</param>
    /// <param name="token">浏览器断开连接时取消操作。</param>
    /// <returns>设计器、预览页面或打印回执。</returns>
    private static async Task<IResult> ShowReportAsync(string action, ReportTemplate template, CancellationToken token)
    {
        using var report = new WebReport();
        await report.LoadContentAsync(template.Content, template.FileName, token);
        // 只给商品模板绑定示例明细，避免在用户的静态模板中新增数据源。
        if (report.Report.Document.FindDataSource("Items")?.Enabled == true)
        {
            report.RegisterJsonData("Items", JsonSerializer.Serialize(new[]
            {
                new { Name = "精装笔记本", Quantity = 2, Amount = 30.00m },
                new { Name = "中性签字笔", Quantity = 3, Amount = 12.00m }
            }));
        }

        if (action == "design") return await report.DesignAsync(token);
        if (action == "preview") return await report.PreviewAsync(token);
        if (action != "print") return Results.NotFound();

        // 只有“静默打印”提交到本机默认队列。普通打印由浏览器打印预览页。
        var printer = (await report.GetPrintersAsync(token)).FirstOrDefault(p => p.IsDefault);
        if (printer is null) return Results.BadRequest("未设置本机默认打印机。");
        var result = await report.PrintAsync(new PrintOptions { PrinterName = printer.Name }, token);
        return result.Success ? Results.Text(result.Message) : Results.BadRequest(result.Message);
    }

    /// <summary>仅允许本机同源页面提交模板和打印，并限制访问前缀。向页面返回报表错误。</summary>
    /// <param name="context">当前浏览器请求。</param>
    /// <param name="next">通过校验后调用的实际处理程序。</param>
    /// <param name="prefix">示例所在的站点前缀。</param>
    /// <returns>当前请求处理完成的任务。</returns>
    private static async Task CheckRequestAsync(HttpContext context, RequestDelegate next, PathString prefix)
    {
        var request = context.Request;
        if (context.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)
            || request.Host.Host is not ("127.0.0.1" or "localhost" or "[::1]")
            || (HttpMethods.IsPost(request.Method)
                && (request.Headers.Origin != $"{request.Scheme}://{request.Host}"
                    || (request.Path != "/designer/session" && request.Headers["X-ArtsReport-Demo"] != "1"))))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (request.PathBase != prefix)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.Headers.XFrameOptions = "SAMEORIGIN";
        try
        {
            await next(context);
        }
        catch (Exception error) when (!context.Response.HasStarted && error is not OperationCanceledException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(error.Message);
        }
    }
}

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ArtsReport.AspNetCore;

/// <summary>供 MVC 控制器和 Minimal API 共用的报表响应，不依赖已释放的报表对象。</summary>
public sealed class WebReportResult : IActionResult, IResult
{
    private readonly Func<HttpContext, IResult> create;

    /// <summary>在响应阶段解析当前站点服务。</summary>
    /// <param name="create">根据当前请求生成 HTTP 响应。</param>
    internal WebReportResult(Func<HttpContext, IResult> create) => this.create = create;

    /// <inheritdoc />
    public Task ExecuteResultAsync(ActionContext context) => ExecuteAsync(context.HttpContext);

    /// <inheritdoc />
    public Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        httpContext.Response.Headers.XContentTypeOptions = "nosniff";
        return create(httpContext).ExecuteAsync(httpContext);
    }
}

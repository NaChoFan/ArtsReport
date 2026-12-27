using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FastReport.Web;
using ArtsReport.Web.Protocol;
using ArtsReport.Web.Runtime;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace ArtsReport.Web.Designer;

/// <summary>每个 ASP.NET 应用独享的有界设计会话。随机凭证仅放在 URL 片段与请求头中。</summary>
internal sealed class DesignSessions : IDisposable
{
    private readonly MemoryCache _sessions = new(new MemoryCacheOptions { SizeLimit = 64 });
    private const int MaximumBytes = 16 * 1024 * 1024;
    private readonly bool _sameOrigin;

    internal DesignSessions(string? designerPath)
    {
        MountPath = new PathString(designerPath ?? "/_artsreport");
        _sameOrigin = designerPath != null;
    }

    /// <summary>中间件和嵌入页面共享同一个挂载路径，避免经过网关时请求落到其他站点。</summary>
    internal PathString MountPath { get; }

    /// <summary>生成设计模型和预览数据。没有保存委托时拒绝创建不能回写的窗口。</summary>
    internal async Task<HtmlString> OpenAsync(WebReport report, HttpContext context)
    {
        var save = report.Designer.SaveMethod ?? throw new InvalidOperationException("请为设计器提供 SaveMethod。");
        var input = report.Report.Snapshot("design");
        var snapshot = await EngineClient.ExecuteAsync(input, context.RequestAborted).ConfigureAwait(false);
        var session = new DesignSession(input, snapshot, save);
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        _sessions.Set(secret, session, new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(30), AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(4), Size = 1
        });
        if (!_sessions.TryGetValue(secret, out _)) throw new InvalidOperationException("当前设计会话已满。");
        var request = context.Request;
        // 显式挂载时只返回路径，避免把内部监听地址、端口或协议暴露给浏览器。
        string origin = _sameOrigin ? "" : $"{request.Scheme}://{request.Host}";
        if (!_sameOrigin && Uri.TryCreate(report.Designer.Path, UriKind.Absolute, out var address) &&
            address.Scheme is "http" or "https" && address.Host is not ("0.0.0.0" or "[::]"))
            origin = address.GetLeftPart(UriPartial.Authority);
        string src = HtmlEncoder.Default.Encode($"{origin}{request.PathBase.Add(MountPath).ToUriComponent()}/index.html#{secret}");
        string width = HtmlEncoder.Default.Encode(report.Width), height = HtmlEncoder.Default.Encode(report.Height);
        return new HtmlString($"<iframe title=\"ArtsReport 设计器\" referrerpolicy=\"no-referrer\" width=\"{width}\" height=\"{height}\" style=\"border:0;width:100%;height:58vh\" src=\"{src}\"></iframe>");
    }

    /// <summary>校验当前窗口的凭证与请求方法，原宿主已包装 JSON 响应，因此会话传输使用纯文本。</summary>
    internal async Task HandleAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentType = "text/plain; charset=utf-8";
        string secret = context.Request.Headers["X-ArtsReport-Session"].ToString();
        if (secret.Length != 64 || !_sessions.TryGetValue(secret, out DesignSession? session) || session is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var token = context.RequestAborted;
        await session.Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (HttpMethods.IsGet(context.Request.Method))
            {
                await context.Response.WriteAsync(JsonSerializer.Serialize(new { content = session.Snapshot.Content, preview = session.Snapshot.PreviewData }), token);
                return;
            }
            if (!HttpMethods.IsPost(context.Request.Method)) { context.Response.StatusCode = 405; return; }
            if (context.Request.ContentLength > MaximumBytes) { context.Response.StatusCode = 413; return; }
            using var body = new MemoryStream();
            byte[] chunk = new byte[81920];
            int count;
            while ((count = await context.Request.Body.ReadAsync(chunk, token)) != 0)
            {
                if (body.Length + count > MaximumBytes) { context.Response.StatusCode = 413; return; }
                body.Write(chunk, 0, count);
            }
            string model = new UTF8Encoding(false, true).GetString(body.GetBuffer(), 0, (int)body.Length);
            var output = await EngineClient.ExecuteAsync(new EngineInput
            {
                Operation = "save", Template = model, Name = session.Name,
                Tables = session.Tables.ToDictionary(name => name, _ => new TableInput())
            }, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // 只接受创建时绑定的委托，成功回执必须晚于业务提交。会话公开编号不含完整访问凭证。
            if (!_sessions.TryGetValue(secret, out _) || session.Save(secret[..32], "report.frx", output.Content) != "OK")
            {
                context.Response.StatusCode = 409;
                return;
            }
            session.Snapshot.Content = model;
            await context.Response.WriteAsync("OK", token);
        }
        finally { session.Gate.Release(); }
    }

    /// <summary>应用关闭时释放所有尚未过期的回调引用。</summary>
    public void Dispose() => _sessions.Dispose();
}

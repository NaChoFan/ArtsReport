using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ArtsReport.Data;
using ArtsReport.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace ArtsReport.AspNetCore.Designer;

/// <summary>管理单个 ASP.NET Core 应用内短时有效的设计窗口。</summary>
internal sealed class DesignerSessions : IDisposable
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly MemoryCache sessions = new(new MemoryCacheOptions { SizeLimit = 64 });
    private PathString mount;

    /// <summary>记录设计器挂载路径，用于生成与资源位置一致的嵌入地址。</summary>
    /// <param name="path">已校验的应用内路径，不含请求的 PathBase。</param>
    /// <exception cref="InvalidOperationException">同一应用重复挂载设计器。</exception>
    internal void Configure(PathString path)
    {
        if (mount.HasValue)
        {
            throw new InvalidOperationException("同一应用只能调用一次 MapArtsReport。");
        }

        mount = path;
    }

    /// <summary>创建设计会话并生成凭证仅位于 URL 片段中的同源 iframe。</summary>
    /// <param name="context">当前打开设计器的业务请求。</param>
    /// <param name="content">独立于样本的模板 JSON。</param>
    /// <param name="preview">已校验的预览样本 JSON，允许为空。</param>
    /// <param name="save">接收保存请求上下文、模板 JSON 和取消信号的回调。为空时使用浏览器保存。</param>
    /// <param name="fileName">浏览器下载模板时使用的文件名。</param>
    /// <returns>可嵌入现有业务页面的 iframe HTML。</returns>
    /// <exception cref="InvalidOperationException">尚未挂载、身份缺少稳定标识或会话容量已满。</exception>
    internal string Open(HttpContext context, string content, string? preview,
        Func<HttpContext, string, CancellationToken, Task>? save, string fileName = "report.artsreport.json")
    {
        if (!mount.HasValue)
        {
            throw new InvalidOperationException("请先在应用启动时调用 MapArtsReport。");
        }

        string? owner = GetOwner(context.User);
        if (owner is null && context.User.Identity?.IsAuthenticated == true)
        {
            throw new InvalidOperationException("已认证的设计请求需要用户标识或名称。");
        }

        // WASM 按文件扩展名选择解析器，FRX 和 XML 在进入会话前已转换为设计器 JSON。
        string name = Path.GetFileName(fileName.Replace('\\', '/'));
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            name = stem.EndsWith(".artsreport", StringComparison.OrdinalIgnoreCase) ? stem + ".json" : stem + ".artsreport.json";
        }

        var session = new DesignerSession
        {
            Owner = owner,
            FileName = name,
            Content = content,
            Preview = preview,
            Save = save
        };
        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        sessions.Set(key, session, new MemoryCacheEntryOptions
        {
            Size = 1,
            SlidingExpiration = TimeSpan.FromMinutes(30),
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(4)
        });
        if (!sessions.TryGetValue(key, out _))
        {
            throw new InvalidOperationException("设计窗口已满，请稍后再试。");
        }

        string path = context.Request.PathBase.Add(mount).ToUriComponent();
        string src = HtmlEncoder.Default.Encode($"{path}/index.html#{key}");
        return $"<iframe title=\"ArtsReport 设计器\" referrerpolicy=\"no-referrer\" style=\"border:0;width:100%;height:58vh\" src=\"{src}\"></iframe>";
    }

    /// <summary>校验来源和凭证，通过独立的 GET 快照与 POST 保存请求隔离预览数据。</summary>
    /// <param name="context">当前设计窗口的读取或保存请求。</param>
    /// <returns>模板及样本、成功标识 OK 或不含业务数据的 HTTP 错误结果。</returns>
    /// <exception cref="OperationCanceledException">请求被取消。</exception>
    internal async Task<IResult> HandleAsync(HttpContext context)
    {
        var request = context.Request;
        bool read = HttpMethods.IsGet(request.Method);
        if (!read && !HttpMethods.IsPost(request.Method))
        {
            context.Response.Headers.Allow = "GET, POST";
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        string origin = request.Headers.Origin.ToString();
        string site = request.Headers["Sec-Fetch-Site"].ToString();
        if ((site.Length > 0 && site != "same-origin") ||
            (origin.Length > 0 && !string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase)))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        string key = request.Headers["X-ArtsReport-Session"].ToString();
        if (key.Length != 64 || !sessions.TryGetValue(key, out DesignerSession? session) || session is null ||
            (session.Owner is not null && session.Owner != GetOwner(context.User)))
        {
            return Results.NotFound();
        }

        if (read)
        {
            return Results.Json(new
            {
                content = session.Content, preview = session.Preview,
                fileName = session.FileName, canSave = session.Save is not null
            }, JsonSerializerOptions.Default);
        }

        if (session.Save is null)
        {
            context.Response.Headers.Allow = "GET";
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        if (request.ContentLength > MaxBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var token = context.RequestAborted;
        await session.SaveLock.WaitAsync(token);
        try
        {
            // 分块上传没有 Content-Length，始终按实际读取字节数执行限制。
            using var input = new MemoryStream();
            var buffer = new byte[81920];
            int count;
            while ((count = await request.Body.ReadAsync(buffer, token)) > 0)
            {
                if (input.Length + count > MaxBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }
                input.Write(buffer, 0, count);
            }

            if (!sessions.TryGetValue(key, out _))
            {
                return Results.Conflict();
            }

            string model = StrictUtf8.GetString(input.GetBuffer(), 0, (int)input.Length);
            await session.Save(context, model, token);
            session.Content = model;
            return Results.Text("OK");
        }
        catch (Exception error) when (error is DecoderFallbackException or InvalidDataException or JsonException
            or FormatException or ReportTemplateSerializationException or ReportDataSourceException)
        {
            return Results.BadRequest();
        }
        finally
        {
            session.SaveLock.Release();
        }
    }

    /// <summary>将身份来源、用户标识和租户组合成会话归属，避免不同来源的同名用户互用。</summary>
    /// <param name="user">当前请求经宿主认证得到的用户。</param>
    /// <returns>已认证用户的稳定标识。匿名或缺少标识时为空。</returns>
    private static string? GetOwner(ClaimsPrincipal user)
    {
        if (user.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
        {
            return null;
        }

        var subject = identity.FindFirst(ClaimTypes.NameIdentifier) ?? identity.FindFirst("sub")
            ?? identity.FindFirst(identity.NameClaimType);
        if (string.IsNullOrEmpty(subject?.Value))
        {
            return null;
        }

        var tenant = identity.FindFirst("tid") ?? identity.FindFirst("tenant_id");
        return JsonSerializer.Serialize(new[] { identity.AuthenticationType, subject.Issuer, subject.Type, subject.Value, tenant?.Value });
    }

    /// <summary>应用停止时释放本实例的会话缓存。</summary>
    public void Dispose() => sessions.Dispose();
}

using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Rendering;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ArtsReport.AspNetCore.Tests.Hosting;

/// <summary>以业务宿主身份通过真实 HTTP 管道验证设计、保存、预览、导出与打印图片。</summary>
public sealed class WebReportHostTests
{
    private const string Header = "X-ArtsReport-Session";
    private const string Session = "artsreport/session";
    private const string Template = """
        <Report>
          <Dictionary>
            <TableDataSource Name="Items" ReferenceName="ds.Items" Enabled="true">
              <Column Name="Name" DataType="System.String" />
            </TableDataSource>
          </Dictionary>
          <ReportPage Name="Page1" PaperWidth="110" PaperHeight="190">
            <DataBand Name="Rows" Height="90" Width="340" DataSource="Items">
              <TextObject Name="Title" Text="BeforeEdit" Width="150" Height="20" />
              <TextObject Name="Value" Text="[Items.Name]" Width="150" Height="20" Top="25" />
            </DataBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>网关前缀与业务挂载点均只出现一次，静态资源可分段读取，纯正文默认由浏览器下载。</summary>
    [Fact]
    public async Task MountUnderPathBaseAndDownloadLocally()
    {
        await using var app = CreateHost("/report/_artsreport");
        app.MapGet("/open", async () =>
        {
            using var web = new WebReport();
            await web.LoadContentAsync("<Report><ReportPage Name=\"Page1\" /></Report>", @"folder\blank.frx");
            return await web.DesignAsync();
        });
        using var client = await StartAsync(app);
        string key = await OpenAsync(client, "report/_artsreport");
        Assert.Matches("^[0-9a-f]{64}$", key);
        const string prefix = "report/_artsreport/";
        string html = await client.GetStringAsync(prefix + "index.html");
        Assert.Contains("<base href=\"/clinic/report/_artsreport/\"", html);
        Assert.Contains("src=\"session.js\"", html);
        Assert.Contains("artsReportSessionReady", await client.GetStringAsync(prefix + "session.js"));
        using var request = new HttpRequestMessage(HttpMethod.Get, prefix + "_framework/ArtsReport.Core.wasm");
        request.Headers.Range = new(0, 3);
        using var range = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, range.StatusCode);
        Assert.Equal("application/wasm", range.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 0, 97, 115, 109 }, await range.Content.ReadAsByteArrayAsync());

        var session = await client.GetFromJsonAsync<JsonElement>(prefix + "session");
        Assert.Equal("blank.artsreport.json", session.GetProperty("fileName").GetString());
        Assert.False(session.GetProperty("canSave").GetBoolean());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("preview").ValueKind);
        using var response = await client.PostAsync(prefix + "session", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    /// <summary>保存仅写入宿主已打开的 FRX，修改可通过预览、PDF 以及两种 PNG 输出再次读取。</summary>
    [Fact]
    public async Task SaveAndRenderOriginalFormat()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".frx");
        await File.WriteAllTextAsync(file, Template);
        try
        {
            await using var app = CreateHost();
            app.MapGet("/{action}", async (string action) =>
            {
                using var data = Tables(9);
                using var web = new WebReport { UseLegacyFrx = true };
                if (action == "open") await web.LoadOrCreateAsync(file);
                else await web.LoadAsync(file);
                web.RegisterData(data);
                return action switch
                {
                    "open" => await web.DesignAsync(),
                    "preview" => await web.PreviewAsync(),
                    _ => await web.ExportAsync(RenderFormat.Pdf)
                };
            });
            using var client = await StartAsync(app);
            await OpenAsync(client);
            var session = await client.GetFromJsonAsync<JsonElement>(Session);
            string content = session.GetProperty("content").GetString()!;
            Assert.Contains("SampleRow", session.GetProperty("preview").GetString());
            Assert.DoesNotContain("SampleRow", content);
            Assert.Contains("ds.Items", content);
            foreach (string bad in new[] { "{", content.Replace("ds.Items", "ds.Private") })
            {
                using var rejected = await client.PostAsync(Session, new StringContent(bad));
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
                Assert.Equal(Template, await File.ReadAllTextAsync(file));
            }

            string edited = content.Replace("BeforeEdit", "AfterEdit");
            using var response = await client.PostAsync(Session, new StringContent(edited));
            Assert.Equal("OK", await response.Content.ReadAsStringAsync());
            Assert.Equal(edited, (await client.GetFromJsonAsync<JsonElement>(Session)).GetProperty("content").GetString());
            string result = await File.ReadAllTextAsync(file);
            Assert.Single(XDocument.Parse(result).Descendants("TableDataSource"));
            Assert.DoesNotContain("SampleRow", result);
            Assert.Contains("AfterEdit", result);
            string html = await client.GetStringAsync("preview");
            Assert.Contains("SampleRow", html);
            Assert.Contains("AfterEdit", html);
            Assert.True((await client.GetByteArrayAsync("pdf")).AsSpan().StartsWith("%PDF-"u8));

            using var data = Tables(9);
            using var print = new WebReport { UseLegacyFrx = true };
            await print.LoadAsync(file);
            print.RegisterData(data);
            byte[] strip = Assert.Single(await print.ExportImagesAsync());
            var pages = await print.ExportImagesAsync(paged: true);
            Assert.True(pages.Count > 1);
            foreach (byte[] image in pages.Append(strip))
            {
                Assert.True(image.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>自定义保存使用新的请求上下文，阻止伪造来源、跨用户访问、非法编码和超大上传。</summary>
    [Fact]
    public async Task AuthorizeAndSerializeCallbackSaves()
    {
        int active = 0;
        int saved = 0;
        await using var app = CreateHost();
        app.MapGet("/open", async () =>
        {
            using var data = Tables(1);
            using var web = new WebReport();
            await web.LoadContentAsync(Template, "receipt.frx");
            web.RegisterData(data);
            web.SaveAsync = async (context, template, token) =>
            {
                Assert.Equal("POST", context.Request.Method);
                Assert.DoesNotContain("SampleRow", template);
                Assert.Equal("Report", XDocument.Parse(template).Root?.Name.LocalName);
                Assert.Equal(1, Interlocked.Increment(ref active));
                await Task.Delay(10, token);
                Interlocked.Increment(ref saved);
                Interlocked.Decrement(ref active);
            };
            return await web.DesignAsync();
        });
        using var client = await StartAsync(app);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Session)).StatusCode);
        client.DefaultRequestHeaders.Add("Test-User", "owner");
        await OpenAsync(client);
        string model = (await client.GetFromJsonAsync<JsonElement>(Session)).GetProperty("content").GetString()!;
        client.DefaultRequestHeaders.Remove("Test-User");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Session)).StatusCode);
        client.DefaultRequestHeaders.Add("Test-User", "someone-else");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(Session, new StringContent(model))).StatusCode);
        client.DefaultRequestHeaders.Remove("Test-User");
        client.DefaultRequestHeaders.Add("Test-User", "owner");
        client.DefaultRequestHeaders.Add("Origin", "https://foreign.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(Session, new StringContent(model))).StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Session, new ByteArrayContent([0xff]))).StatusCode);
        using var large = new ByteArrayContent(new byte[16 * 1024 * 1024 + 1]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(Session, large)).StatusCode);
        Assert.Equal(0, saved);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            using var response = await client.PostAsync(Session, new StringContent(model));
            Assert.Equal("OK", await response.Content.ReadAsStringAsync());
        }));
        Assert.Equal(3, saved);
    }

    /// <summary>允许首次保存时创建草稿，后续保存仍绑定原始路径。</summary>
    [Fact]
    public async Task CreateFileOnFirstSave()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".artsreport.json");
        try
        {
            await using var app = CreateHost();
            app.MapGet("/open", async () =>
            {
                using var web = new WebReport();
                await web.LoadOrCreateAsync(path);
                return await web.DesignAsync();
            });
            using var client = await StartAsync(app);
            await OpenAsync(client);
            string content = (await client.GetFromJsonAsync<JsonElement>(Session)).GetProperty("content").GetString()!;
            Assert.False(File.Exists(path));
            for (int i = 0; i < 2; i++)
            {
                using var response = await client.PostAsync(Session, new StringContent(content));
                Assert.Equal("OK", await response.Content.ReadAsStringAsync());
                using var check = new WebReport();
                await check.LoadAsync(path);
                Assert.NotEmpty(check.Report.Document.Pages);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>拒绝根路径、站外地址、路径回退和查询字符串。</summary>
    /// <param name="path">待拒绝的挂载点。</param>
    [Theory]
    [InlineData("/")]
    [InlineData("//foreign.invalid")]
    [InlineData("/report/../outside")]
    [InlineData("/report?test")]
    [InlineData("report")]
    public async Task RejectInvalidMount(string path)
    {
        await using var app = WebApplication.CreateBuilder().Build();
        Assert.Throws<ArgumentException>(() => app.MapArtsReport(path));
    }

    /// <summary>创建带虚拟目录和测试身份中间件的宿主。</summary>
    /// <param name="mount">自定义挂载点。空值使用 SDK 默认路径。</param>
    /// <returns>还未启动的业务应用。</returns>
    private static WebApplication CreateHost(string? mount = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddArtsReport();
        var app = builder.Build();
        app.UsePathBase("/clinic");
        app.UseRouting();
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers["Test-User"].ToString() is { Length: > 0 } name)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, name)], "Test"));
            }
            await next(context);
        });
        if (mount is null) app.MapArtsReport();
        else app.MapArtsReport(mount);
        app.MapFallback(() => "fallback");
        return app;
    }

    /// <summary>仅在回环地址绑定临时端口。</summary>
    /// <param name="app">已配置业务路由的报表宿主。</param>
    /// <returns>以虚拟目录为基址的无代理客户端。</returns>
    private static async Task<HttpClient> StartAsync(WebApplication app)
    {
        await app.StartAsync();
        return new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            BaseAddress = new Uri(app.Urls.Single() + "/clinic/")
        };
    }

    /// <summary>模拟浏览器读取 iframe 片段并设置会话请求头。</summary>
    /// <param name="client">当前用户的客户端。</param>
    /// <param name="mount">期望的挂载位置。</param>
    /// <returns>片段中的随机令牌。</returns>
    private static async Task<string> OpenAsync(HttpClient client, string mount = "artsreport")
    {
        string html = await client.GetStringAsync("open");
        string key = Regex.Match(html, $"/clinic/{mount}/index\\.html#([a-f0-9]{{64}})").Groups[1].Value;
        Assert.NotEmpty(key);
        client.DefaultRequestHeaders.Add(Header, key);
        return key;
    }

    /// <summary>生成可跨页的单据业务样本。</summary>
    /// <param name="count">订单行数。</param>
    /// <returns>含 Items 表的数据集。</returns>
    private static DataSet Tables(int count)
    {
        var data = new DataSet();
        var table = data.Tables.Add("Items");
        table.Columns.Add("Name");
        for (int i = 0; i < count; i++) table.Rows.Add($"SampleRow{i}");
        return data;
    }
}

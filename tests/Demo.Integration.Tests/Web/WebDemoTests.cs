using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using ArtsReport.Integration;
using Demo.Web;

namespace Demo.Integration.Tests.Web;

/// <summary>验证浏览器提交模板的真实 HTTP 流程，不调用系统打印机。</summary>
public sealed class WebDemoTests
{
    /// <summary>非根路径下所有资源均留在同一前缀，预览仍检查来源且不接触设备。</summary>
    /// <returns>验证子路径首页、资源和授权预览请求的任务。</returns>
    [Fact]
    public async Task ServesOnlyConfiguredSubpathAndRetainsOriginCheck()
    {
        await using var app = Program.Build(["--urls", "http://127.0.0.1:0", "--PathBase", "/erp/reports"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/erp/reports/") };
        using var root = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.NotFound, root.StatusCode);
        Assert.Contains("app.js", await client.GetStringAsync(""));
        Assert.Contains("<base href=\"/erp/reports/designer/\"", await client.GetStringAsync("designer/index.html"));
        Assert.NotEmpty(await client.GetByteArrayAsync("designer/_framework/blazor.boot.json"));
        // 本机回环地址上的设计器分段提取 WASM，普通整文件请求不能验证此契约。
        using var range = new HttpRequestMessage(HttpMethod.Get, "designer/_framework/dotnet.native.wasm");
        range.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 262143);
        using var chunk = await client.SendAsync(range);
        Assert.Equal(HttpStatusCode.PartialContent, chunk.StatusCode);
        Assert.Equal(0L, chunk.Content.Headers.ContentRange?.From);
        Assert.Equal(262143L, chunk.Content.Headers.ContentRange?.To);
        Assert.Equal(262144, (await chunk.Content.ReadAsByteArrayAsync()).Length);
        var template = new { fileName = "hello.artsreport.json", content = await client.GetStringAsync("hello.artsreport.json") };
        using var denied = await client.PostAsJsonAsync("api/preview", template);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        client.DefaultRequestHeaders.Add("Origin", app.Urls.Single());
        using var missingHeader = await client.PostAsJsonAsync("api/design", template);
        Assert.Equal(HttpStatusCode.Forbidden, missingHeader.StatusCode);
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");
        await OpenDesignerAsync(client, template.fileName, template.content);
        using var preview = await client.PostAsJsonAsync("api/preview", template);
        preview.EnsureSuccessStatusCode();
        Assert.Contains("42.00", WebUtility.HtmlDecode(await preview.Content.ReadAsStringAsync()));
    }

    /// <summary>示例页面、按钮事件、设计器和 WASM 资源均从当前构建产物加载。</summary>
    /// <returns>全部页面读取完成的任务。</returns>
    [Fact]
    public async Task ServesPageAndPackagedDesigner()
    {
        await using var app = Program.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        string page = await client.GetStringAsync("/");
        string script = await client.GetStringAsync("/app.js");
        foreach (string name in new[] { "choose", "design", "preview", "print", "silentPrint" })
        {
            Assert.Contains($"id=\"{name}\"", page);
            Assert.Contains($"'#{name}').onclick", script);
        }
        Assert.Contains("<base href=\"/designer/\"", await client.GetStringAsync("/designer/"));
        Assert.Contains("artsReportHost", await client.GetStringAsync("/designer/host-bridge.js"));
        Assert.Contains("artsReportSessionReady", await client.GetStringAsync("/designer/session.js"));
        Assert.NotEmpty(await client.GetByteArrayAsync("/designer/_framework/blazor.boot.json"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/examples")).StatusCode);
    }

    /// <summary>核对同一份商品明细在设计器 F5 和浏览器预览中可见，模板文件本身不含业务行。</summary>
    /// <returns>完成模板、临时预览数据和打印所用 HTML 的检查任务。</returns>
    [Fact]
    public async Task BindsItemsForDesignerAndPreview()
    {
        await using var app = Program.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("Origin", app.Urls.Single());
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");

        const string fileName = "hello.artsreport.json";
        string content = await client.GetStringAsync(fileName);
        var session = await OpenDesignerAsync(client, fileName, content);
        string preview = session.GetProperty("preview").GetString()!;
        using var report = await Report.FromStringAsync(session.GetProperty("content").GetString()!);
        await report.SetDesignerPreviewDataAsync(preview);
        using var data = JsonDocument.Parse(preview);
        var items = data.RootElement.GetProperty("dataSources").GetProperty("Items").EnumerateArray().ToArray();
        Assert.Equal(new[] { "精装笔记本", "中性签字笔" }, items.Select(i => i.GetProperty("Name").GetString()));
        Assert.Equal(5, items.Sum(i => i.GetProperty("Quantity").GetInt32()));
        Assert.Equal(42m, items.Sum(i => i.GetProperty("Amount").GetDecimal()));

        using var response = await client.PostAsJsonAsync("/api/preview", new { fileName, content });
        response.EnsureSuccessStatusCode();
        string html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("42.00", html);
        foreach (var name in new[] { "精装笔记本", "中性签字笔" })
        {
            Assert.DoesNotContain(name, content);
            Assert.DoesNotContain(name, session.GetProperty("content").GetString());
            Assert.Contains(name, html);
        }
    }

    /// <summary>选取不同格式的静态模板时无需提供商品数据，预览按原内容输出。</summary>
    /// <param name="extension">JSON、XML 或 FRX 扩展名。</param>
    /// <returns>模板往返及 HTTP 渲染完成的任务。</returns>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task PreviewsSelectedTemplate(string extension)
    {
        await using var app = Program.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("Origin", app.Urls.Single());
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");

        const string template = """
            {"name":"Static","pages":[{"name":"Page1","bands":[{"name":"Title","kind":"ReportTitle","height":20,
             "components":[{"$type":"text","name":"Caption","width":180,"height":12,"text":"Demo-123"}]}]}]}
            """;
        using var report = await Report.FromStringAsync(template);
        string fileName = $"report.{extension}";
        string content = await report.SaveContentAsync(fileName);

        var session = await OpenDesignerAsync(client, fileName, content);
        Assert.Equal(JsonValueKind.Null, session.GetProperty("preview").ValueKind);
        using var response = await client.PostAsJsonAsync("/api/preview", new { fileName, content });
        string html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, html);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Demo-123", html);
    }

    /// <summary>即使运行在本机也拒绝跨站打印。只提交无效正文，不可能发起设备作业。</summary>
    /// <returns>拒绝请求和错误响应校验完成的任务。</returns>
    [Fact]
    public async Task RejectsCrossOriginAndInvalidRequests()
    {
        await using var app = Program.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        var invalidTemplate = new { fileName = "invalid.json", content = "invalid" };
        using var missing = await client.PostAsJsonAsync("/api/print", invalidTemplate);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        using var crossOrigin = await client.PostAsJsonAsync("/api/print", invalidTemplate);
        Assert.Equal(HttpStatusCode.Forbidden, crossOrigin.StatusCode);

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", app.Urls.Single());
        using var invalid = await client.PostAsJsonAsync("/api/preview", invalidTemplate);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        const string external = """
            {"name":"External","dataSources":[{"name":"Csv","kind":"Csv","enabled":true,"source":"test.csv"}],"pages":[{"name":"Page1"}]}
            """;
        var request = new { fileName = "external.json", content = external };
        using var denied = await client.PostAsJsonAsync("/api/preview", request);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Contains("数据源", await denied.Content.ReadFromJsonAsync<string>());
        using var deniedDesign = await client.PostAsJsonAsync("/api/design", request);
        Assert.Equal(HttpStatusCode.BadRequest, deniedDesign.StatusCode);
    }

    /// <summary>模拟浏览器从同源设计器读取会话，上传的模板只能下载，不能写入服务器。</summary>
    /// <param name="client">已配置示例子路径和同源请求头的 HTTP 客户端。</param>
    /// <param name="fileName">上传的模板文件名。</param>
    /// <param name="content">模板正文。</param>
    /// <returns>设计器读取的原始会话快照。</returns>
    private static async Task<JsonElement> OpenDesignerAsync(HttpClient client, string fileName, string content)
    {
        using var response = await client.PostAsJsonAsync("api/design", new { fileName, content });
        string html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, html);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        string src = XElement.Parse(html).Attribute("src")!.Value;
        Assert.StartsWith(client.BaseAddress!.AbsolutePath + "designer/index.html#", src);
        string key = new Uri(client.BaseAddress, src).Fragment[1..];
        Assert.Matches("^[a-f0-9]{64}$", key);
        using var sessionClient = new HttpClient { BaseAddress = client.BaseAddress };
        sessionClient.DefaultRequestHeaders.Add("X-ArtsReport-Session", key);
        var session = await sessionClient.GetFromJsonAsync<JsonElement>("designer/session");
        string downloadName = fileName.EndsWith(".json", StringComparison.Ordinal) ? fileName : Path.ChangeExtension(fileName, ".artsreport.json");
        Assert.Equal(downloadName, session.GetProperty("fileName").GetString());
        Assert.False(session.GetProperty("canSave").GetBoolean());
        sessionClient.DefaultRequestHeaders.Add("Origin", client.BaseAddress.GetLeftPart(UriPartial.Authority));
        using var write = await sessionClient.PostAsync("designer/session", new StringContent("invalid"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, write.StatusCode);
        return session;
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Demo.Web;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Integration.Tests.Examples;

/// <summary>验证 NuGet 包接入、Web 演示台在线调参、设计器资源与保存流程及打印保护。</summary>
public sealed class DirectDemoTests
{
    /// <summary>三格式独立绑定、参数、脚本、HTML/PDF/PNG 与模板往返。</summary>
    [Theory]
    [InlineData("sales.artsreport.json")]
    [InlineData("sales.artsreport.xml")]
    [InlineData("sales.frx")]
    public async Task IndependentDllCallsProduceRealOutput(string name)
    {
        using var report = new Report();
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, "templates", name));
        report.SetParameter("Customer", "直接调用客户");

        var rows = new[] { new { Name = "直接调用商品", Quantity = 3, Price = 12.5m } };
        report.RegisterData("Items", rows, row => new Dictionary<string, object?>
        {
            ["Name"] = row.Name,
            ["Quantity"] = row.Quantity,
            ["Price"] = row.Price,
            ["Amount"] = row.Quantity * row.Price
        });

        await report.ExecuteScriptAsync("Parameters.Set(\"Caption\", (string)Parameters.Get(\"Customer\") + \" · 直接脚本标题\");");

        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        foreach (string expected in new[] { "直接调用客户", "直接调用商品", "37.5", "直接脚本标题" })
        {
            Assert.Contains(expected, html);
        }

        Assert.Equal("%PDF-", Encoding.ASCII.GetString((await report.RenderAsync(RenderFormat.Pdf)).Content, 0, 5));

        var pages = await report.PrepareAsync();
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, (await report.RenderPageAsync(pages, 0))[..8]);

        using var copy = new Report();
        await copy.LoadContentAsync(await report.SaveContentAsync(name), name);
        Assert.Equal(report.Document.Name, copy.Document.Name);
    }

    /// <summary>验证 Web 演示台可独立提供首页脚本和随包部署的设计器资源，两者具有各自的访问前缀。</summary>
    /// <returns>本地 HTTP 服务完成资源核对并释放后的任务。</returns>
    [Fact]
    public async Task WebServesPackagedDesignerFromApplicationOutput()
    {
        Assert.DoesNotContain(typeof(WebDemo).Assembly.GetReferencedAssemblies(), item => item.Name == "Demo.WebSupport");
        await using var app = WebDemo.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        Assert.NotEmpty(await client.GetByteArrayAsync("/js/playground.js"));
        Assert.Contains("<base href=\"/designer/\"", await client.GetStringAsync("/designer/"));
        // 对照实际部署的文件，避免仓库中另一个版本的设计器被映射到同一地址。
        foreach (string relative in new[] { "_framework/blazor.boot.json", "host-bridge.js" })
        {
            byte[] deployed = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "designer", relative));
            Assert.NotEmpty(deployed);
            Assert.Equal(deployed, await client.GetByteArrayAsync("/designer/" + relative));
        }
    }

    /// <summary>验证 Web 演示台统一元数据清单、在线参数运行接口、直调 REST 路由及设计器安全持久化闭环。</summary>
    [Fact]
    public async Task WebPlaygroundCatalogRunAndDesignRoutesWorkEndToEnd()
    {
        await using var app = WebDemo.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();

        using var client = new HttpClient
        {
            BaseAddress = new Uri(app.Urls.Single()),
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");

        // 1. 验证首页与 /api/examples 返回完整开发者元数据（用途、签名、预期效果、参数规格、真实源码）。
        string indexHtml = await client.GetStringAsync("/");
        Assert.Contains("playground.js", indexHtml);
        Assert.Contains("runExampleButton", indexHtml);

        string catalogJson = await client.GetStringAsync("/api/examples");
        using JsonDocument catalogDoc = JsonDocument.Parse(catalogJson);
        Assert.True(catalogDoc.RootElement.GetArrayLength() >= 30);

        foreach (JsonElement item in catalogDoc.RootElement.EnumerateArray())
        {
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("title").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("apiSignature").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("summary").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("expectedEffect").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("sourceCode").GetString()));
        }

        // 2. 验证通过在线参数实时试调示例（含自定义标题与 31 种格式切换、旧纸断打）。
        using (HttpResponseMessage runParam = await client.PostAsJsonAsync(
            "/api/examples/web-set-parameter/run",
            new { parameters = new Dictionary<string, string> { ["caption"] = "在线试调自定义标题" } }))
        {
            runParam.EnsureSuccessStatusCode();
            using JsonDocument runDoc = JsonDocument.Parse(await runParam.Content.ReadAsStringAsync());
            Assert.Contains("在线试调自定义标题", runDoc.RootElement.GetProperty("htmlPreview").GetString());
        }

        using (HttpResponseMessage runExport = await client.PostAsJsonAsync(
            "/api/examples/export-sales-formats/run",
            new { parameters = new Dictionary<string, string> { ["format"] = "Pdf", ["caption"] = "在线PDF导出" } }))
        {
            runExport.EnsureSuccessStatusCode();
            using JsonDocument runDoc = JsonDocument.Parse(await runExport.Content.ReadAsStringAsync());
            byte[] pdfBytes = Convert.FromBase64String(runDoc.RootElement.GetProperty("base64Content").GetString()!);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));
        }

        using (HttpResponseMessage runContinuation = await client.PostAsJsonAsync(
            "/api/examples/layout-continuation-print/run",
            new { parameters = new Dictionary<string, string> { ["totalRows"] = "20", ["skipRows"] = "8", ["startRow"] = "9" } }))
        {
            runContinuation.EnsureSuccessStatusCode();
            using JsonDocument runDoc = JsonDocument.Parse(await runContinuation.Content.ReadAsStringAsync());
            byte[] pngBytes = Convert.FromBase64String(runDoc.RootElement.GetProperty("base64Content").GetString()!);
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, pngBytes[..8]);
        }

        // 3. 验证单职责直调 REST 路由仍然完整可用。
        async Task<HttpResponseMessage> PostAsync(string path, object? body = null)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(path, body ?? new { });
            response.EnsureSuccessStatusCode();
            return response;
        }

        using (HttpResponseMessage r = await PostAsync("/api/create")) Assert.Contains("创建", await r.Content.ReadAsStringAsync());
        using (HttpResponseMessage r = await PostAsync("/api/load")) Assert.Contains("第一张报表", await r.Content.ReadAsStringAsync());
        using (HttpResponseMessage r = await PostAsync("/api/data"))
        {
            string html = await r.Content.ReadAsStringAsync();
            Assert.Contains("Web 示例商品", html);
            Assert.Contains("200", html);
        }
        using (HttpResponseMessage r = await PostAsync("/api/parameter", new { caption = "HTTP参数标题" }))
        {
            Assert.Contains("HTTP参数标题", await r.Content.ReadAsStringAsync());
        }
        using (HttpResponseMessage r = await PostAsync("/api/script")) Assert.Contains("脚本计算结果：5", await r.Content.ReadAsStringAsync());
        using (HttpResponseMessage r = await PostAsync("/api/pdf")) Assert.Equal("%PDF-", Encoding.ASCII.GetString(await r.Content.ReadAsByteArrayAsync(), 0, 5));
        using (HttpResponseMessage r = await PostAsync("/api/preview")) Assert.Contains("Hello ArtsReport", await r.Content.ReadAsStringAsync());
        using (HttpResponseMessage r = await PostAsync("/api/viewer")) Assert.Contains("上海门店", await r.Content.ReadAsStringAsync());

        // 4. 验证在线设计器模板创建、严格校验保存、重开与防损坏保护。
        using HttpResponseMessage designResponse = await PostAsync("/api/design");
        using JsonDocument designDoc = JsonDocument.Parse(await designResponse.Content.ReadAsStringAsync());
        string templateId = designDoc.RootElement.GetProperty("templateId").GetString()!;
        string originalPath = designDoc.RootElement.GetProperty("path").GetString()!;
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "ReportTemp"), Path.GetDirectoryName(originalPath));

        using var edited = new Report();
        await edited.LoadContentAsync(designDoc.RootElement.GetProperty("content").GetString()!, "report.artsreport.json");
        edited.Document.Name = "设计后的模板";

        using (HttpResponseMessage saveResponse = await PostAsync("/api/save", new
        {
            templateId,
            content = await edited.SaveContentAsync("report.artsreport.json")
        }))
        {
            using JsonDocument savedResult = JsonDocument.Parse(await saveResponse.Content.ReadAsStringAsync());
            Assert.Equal(originalPath, savedResult.RootElement.GetProperty("path").GetString());
        }

        using (var saved = new Report())
        {
            await saved.LoadAsync(originalPath);
            Assert.Equal("设计后的模板", saved.Document.Name);
        }

        using (HttpResponseMessage reopen = await PostAsync("/api/design", new { templateId }))
        {
            using JsonDocument reopened = JsonDocument.Parse(await reopen.Content.ReadAsStringAsync());
            using var reopenedReport = new Report();
            await reopenedReport.LoadContentAsync(reopened.RootElement.GetProperty("content").GetString()!, "report.artsreport.json");
            Assert.Equal("设计后的模板", reopenedReport.Document.Name);
            Assert.Equal(originalPath, reopened.RootElement.GetProperty("path").GetString());
        }

        byte[] savedBytes = await File.ReadAllBytesAsync(originalPath);
        using (HttpResponseMessage bad = await client.PostAsJsonAsync("/api/save", new { templateId, content = "bad" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }
        Assert.Equal(savedBytes, await File.ReadAllBytesAsync(originalPath));

        using (HttpResponseMessage traversal = await client.PostAsJsonAsync("/api/save", new { templateId = "../outside", content = "bad" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);
        }

        File.Delete(originalPath);

        string source = await client.GetStringAsync("/api/source");
        Assert.Contains("WebReportExamples", source);
        Assert.DoesNotContain("Demo.Shared", source);
        Assert.DoesNotContain("Demo.Business", source);
    }

    /// <summary>未确认、绕过打印确认或跨站请求不能触发打印，非法模板不能保存。</summary>
    [Fact]
    public async Task WebRejectsUnconfirmedPrintAndInvalidSave()
    {
        await using var app = WebDemo.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        // 缺少同源自定义头直接拒绝 403。
        using (HttpResponseMessage denied = await client.PostAsJsonAsync("/api/print", new { confirmed = false }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");

        using (HttpResponseMessage unconfirmed = await client.PostAsJsonAsync("/api/print", new { confirmed = false }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        }

        // 不允许通过通用 /api/examples/web-server-print/run 绕过显式打印确认。
        using (HttpResponseMessage bypass = await client.PostAsJsonAsync("/api/examples/web-server-print/run", new { }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bypass.StatusCode);
        }

        using (HttpResponseMessage invalid = await client.PostAsJsonAsync("/api/save", new { content = "bad" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using (HttpResponseMessage unknown = await client.PostAsJsonAsync("/api/examples/not-exists/run", new { }))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }
    }
}

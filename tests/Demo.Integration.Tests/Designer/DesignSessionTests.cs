using Demo.WebSupport.Hosting;
using Demo.WebSupport.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Integration.Tests.Designer;

/// <summary>直接使用演示宿主的真实回环HTTP，不启动窗口、浏览器或打印后端。</summary>
public sealed class DesignSessionTests
{
    /// <summary>设计地址直达专用页面，不能再通过旧Demo表单或Gallery脚本启动。</summary>
    [Fact]
    public async Task DesignWindowOpensDedicatedDesignerPage()
    {
        using Report report = await CreateReportAsync();
        await using DemoDesignSession session = await DemoDesignSession.StartAsync(report);
        Assert.Equal("/design-session.html", session.Address.AbsolutePath);
        using HttpClient client = CreateClient();
        string html = await client.GetStringAsync(session.Address);
        Assert.Contains("src=\"/design-session.js\"", html);
        Assert.DoesNotContain("src=\"/app.js\"", html);
        Assert.DoesNotContain("销售发货单集成", html);
        Assert.DoesNotContain("id=\"sample\"", html);
        string script = await client.GetStringAsync(new Uri(session.Address, "/design-session.js"));
        Assert.Contains("/designer/", script);
        Assert.Contains("bridge.open(template.content, template.fileName)", script);
        Assert.DoesNotContain("location.replace", script);
    }
    private const string Template = """
        {"name":"原始模板","parameters":[{"name":"Caption","defaultValue":"默认"}],"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"name":"Page1","bands":[{"name":"Title","kind":"ReportTitle","height":15,"components":[{"$type":"text","name":"Caption","width":180,"height":10,"expression":"[Parameters.Caption]"}]},{"name":"Data","kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Name","width":180,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>设计专用宿主不映射设备或打印业务入口，不能绕过Report注入的禁用打印适配器。</summary>
    [Fact]
    public async Task DesignHostDoesNotExposeDeviceOrBusinessEndpoints()
    {
        using Report report = await CreateReportAsync();
        await using DemoDesignSession session = await DemoDesignSession.StartAsync(report);
        using HttpClient client = CreateClient();
        using HttpResponseMessage printers = await client.GetAsync(new Uri(session.Address, "/api/printers"));
        Assert.Equal(HttpStatusCode.NotFound, printers.StatusCode);
        foreach (string path in new[] { "/api/print", "/api/preview", "/api/pdf" })
        {
            // 无有效打印数据；即使门禁回归也不允许本测试形成真实打印请求。
            using HttpResponseMessage response = await client.PostAsync(new Uri(session.Address, path), new StringContent("not-json", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        Assert.False(session.Completion.IsCompleted);
    }

    /// <summary>三种模板通过显式应用替换，宿主运行时绑定不被设计快照覆盖。</summary>
    [Theory]
    [InlineData("report.json")]
    [InlineData("report.xml")]
    [InlineData("report.frx")]
    public async Task ExplicitApplyPreservesHostBindings(string fileName)
    {
        using Report report = await CreateReportAsync();
        await using DemoDesignSession session = await DemoDesignSession.StartAsync(report);
        using HttpClient client = CreateClient();
        Uri endpoint = Endpoint(session);
        DemoTemplate snapshot = (await client.GetFromJsonAsync<DemoTemplate>(endpoint))!;
        using Report edited = new();
        await edited.LoadContentAsync(snapshot.Content, snapshot.FileName);
        edited.Document.Name = "设计后模板";
        DemoTemplate submission = new() { Content = await edited.SaveContentAsync(fileName), FileName = fileName };
        using HttpResponseMessage response = await client.PostAsJsonAsync(endpoint, submission);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        // 收到HTTP成功只代表候选已验证；宿主仍须显式Apply，不能提前替换业务模型。
        Assert.Equal("原始模板", report.Document.Name);
        await session.ApplyAsync(report);
        Assert.Equal("设计后模板", report.Document.Name);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("宿主参数", html);
        Assert.Contains("宿主数据", html);
        using HttpResponseMessage duplicate = await client.PostAsJsonAsync(endpoint, submission);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    /// <summary>失败或缺少同源请求头的提交不完成会话，合法重试仍可应用。</summary>
    [Fact]
    public async Task RejectedSubmissionAllowsRetry()
    {
        using Report report = await CreateReportAsync();
        await using DemoDesignSession session = await DemoDesignSession.StartAsync(report);
        Uri endpoint = Endpoint(session);
        using HttpClient anonymous = new() { Timeout = TimeSpan.FromSeconds(10) };
        DemoTemplate valid = new() { Content = Template };
        using HttpResponseMessage forbidden = await anonymous.PostAsJsonAsync(endpoint, valid);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using HttpClient client = CreateClient();
        using HttpResponseMessage invalid = await client.PostAsJsonAsync(endpoint, new DemoTemplate { Content = "bad" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.False(session.Completion.IsCompleted);
        await session.ApplyAsync(report);
        Assert.Equal("原始模板", report.Document.Name);
        using HttpResponseMessage retry = await client.PostAsJsonAsync(endpoint, valid);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>快照与之后的宿主编辑隔离，未知标识不能读取或应用模板。</summary>
    [Fact]
    public async Task SnapshotAndSessionIdentifiersAreIsolated()
    {
        using Report report = await CreateReportAsync();
        await using DemoDesignSession first = await DemoDesignSession.StartAsync(report);
        report.Document.Name = "宿主之后的编辑";
        await using DemoDesignSession second = await DemoDesignSession.StartAsync(report);
        using HttpClient client = CreateClient();
        DemoTemplate snapshot = (await client.GetFromJsonAsync<DemoTemplate>(Endpoint(first)))!;
        using Report saved = new();
        await saved.LoadContentAsync(snapshot.Content, snapshot.FileName);
        Assert.Equal("原始模板", saved.Document.Name);
        Uri other = new(Endpoint(first), Endpoint(second).AbsolutePath);
        using HttpResponseMessage missing = await client.GetAsync(other);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using HttpResponseMessage rejected = await client.PostAsJsonAsync(other, snapshot);
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        Assert.False(first.Completion.IsCompleted);
        Assert.False(second.Completion.IsCompleted);
    }

    /// <summary>未应用退出不改变宿主模板，释放后真实监听不可继续访问。</summary>
    [Fact]
    public async Task ClosingWithoutApplyStopsListenerAndKeepsDocument()
    {
        using Report report = await CreateReportAsync();
        DemoDesignSession session = await DemoDesignSession.StartAsync(report);
        Uri endpoint = Endpoint(session);
        using HttpClient client = CreateClient();
        try
        {
            using HttpResponseMessage ready = await client.GetAsync(endpoint);
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            await session.ApplyAsync(report);
            Assert.Equal("原始模板", report.Document.Name);
        }
        finally { await session.DisposeAsync(); }
        // 会话关闭必须结束对Completion的等待，不能遗留永不完成的任务。
        Assert.True(session.Completion.IsCanceled);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(endpoint));
        Assert.Equal("原始模板", report.Document.Name);
    }

    /// <summary>停止监听不撤销已验证的显式提交，宿主仍可消费其结果。</summary>
    [Fact]
    public async Task AcceptedResultSurvivesHostShutdown()
    {
        using Report report = await CreateReportAsync();
        DemoDesignSession session = await DemoDesignSession.StartAsync(report);
        using HttpClient client = CreateClient();
        try
        {
            DemoTemplate submission = new() { Content = Template.Replace("原始模板", "显式提交", StringComparison.Ordinal) };
            using HttpResponseMessage response = await client.PostAsJsonAsync(Endpoint(session), submission);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { await session.DisposeAsync(); }
        Assert.True(session.Completion.IsCompletedSuccessfully);
        await session.ApplyAsync(report);
        Assert.Equal("显式提交", report.Document.Name);
    }

    private static async Task<Report> CreateReportAsync()
    {
        Report report = new();
        await report.LoadContentAsync(Template, "report.json");
        report.SetParameter("Caption", "宿主参数");
        report.RegisterJsonData("Items", """[{"Name":"宿主数据"}]""");
        return report;
    }

    private static HttpClient CreateClient()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");
        return client;
    }

    private static Uri Endpoint(DemoDesignSession session) =>
        new(session.Address, "/api/design-sessions/" + session.Address.Query["?session=".Length..]);
}

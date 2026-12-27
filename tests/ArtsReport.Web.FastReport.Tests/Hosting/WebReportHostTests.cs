using System.Buffers.Binary;
using System.Data;
using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using FastReport.Export.Image;
using FastReport.Web;
using FastReport.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArtsReport.Web.FastReport.Tests.Hosting;

/// <summary>验证业务宿主仅引用兼容项目即可携带运行时和设计器。</summary>
public sealed class WebReportHostTests
{
    /// <summary>原有注入、预览、连续纸及分页文件均使用同一份已准备结果。</summary>
    [Fact]
    public async Task PrepareAndExport()
    {
        using var data = Tables(9);
        var web = Create(data);
        Assert.True(web.Report.Prepare());
        using var services = new ServiceCollection().AddFastReport().BuildServiceProvider();
        var query = GetReportServiceParams.ParseRequest(new DefaultHttpContext().Request);
        var html = await services.GetRequiredService<IReportService>().GetReportAsync(web, query, default);
        Assert.Contains("A001", html);
        var png = services.GetRequiredService<IPrintService>().ExportPng(web);
        var export = new ImageExport { ImageFormat = ImageExportFormat.Png };
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
        try
        {
            web.Report.Export(export, path);
            Assert.True(export.GeneratedFiles.Count > 1);
            Assert.Equal(718 * export.GeneratedFiles.Count, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
            foreach (string file in export.GeneratedFiles)
                Assert.Equal(415, BinaryPrimitives.ReadInt32BigEndian(File.ReadAllBytes(file).AsSpan(16)));
        }
        finally { foreach (string file in export.GeneratedFiles) File.Delete(file); }
    }

    /// <summary>按真实 HTTP 请求验证设计会话、资源、无效凭证隔离和重复保存回调。</summary>
    [Theory]
    [InlineData("", null)]
    [InlineData("", "/report/_artsreport")]
    [InlineData("/clinic", "/billing/designer")]
    public async Task DesignAndSaveThroughExistingHost(string pathBase, string? mount)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        if (mount == null) builder.Services.AddFastReport();
        else builder.Services.AddFastReport(mount);
        await using var app = builder.Build();
        app.UsePathBase(pathBase);
        app.UseRouting();
        app.UseFastReport();
        var saved = new System.Collections.Concurrent.ConcurrentQueue<string>();
        app.MapGet("/open", async () =>
        {
            using var data = Tables(1);
            var web = Create(data);
            web.Mode = WebReportMode.Designer;
            if (mount != null) web.Designer.Path = "http://internal.invalid:5000/WebReportDesigner/index.html";
            web.Report.Dictionary.Clear();
            web.Designer.SaveMethod = (_, _, content) => { saved.Enqueue(content); return "OK"; };
            return Results.Content((await web.Render()).Value, "text/html");
        });
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        string html = await client.GetStringAsync(pathBase + "/open");
        string src = System.Text.RegularExpressions.Regex.Match(html, "src=\"([^\"]+)\"").Groups[1].Value;
        string prefix = pathBase + (mount ?? "/_artsreport") + "/";
        if (mount != null)
        {
            Assert.StartsWith(prefix + "index.html#", src);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(pathBase + "/_artsreport/index.html")).StatusCode);
        }
        else Assert.StartsWith(client.BaseAddress!.GetLeftPart(UriPartial.Authority) + prefix, src);
        var address = new Uri(client.BaseAddress!, src);
        string page = await client.GetStringAsync(address);
        Assert.Contains("session.js", page);
        Assert.Contains($"<base href=\"{prefix}\"", page);
        Assert.NotEmpty(await client.GetByteArrayAsync(prefix + "_framework/blazor.boot.json"));
        string endpoint = prefix + "session";
        using var rejected = await client.GetAsync(endpoint);
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        client.DefaultRequestHeaders.Add("X-ArtsReport-Session", address.Fragment[1..]);
        using var message = JsonDocument.Parse(await client.GetStringAsync(endpoint));
        string model = message.RootElement.GetProperty("content").GetString()!;
        Assert.Contains("A001", message.RootElement.GetProperty("preview").GetString());
        Assert.DoesNotContain("A001", model);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var body = new StringContent(model);
            using var response = await client.PostAsync(endpoint, body);
            Assert.Equal("OK", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(2, saved.Count);
        foreach (var content in saved)
        {
            Assert.StartsWith("<?xml", content);
            Assert.Contains("[门店.名称]", content);
            Assert.DoesNotContain("A001", content);
            Assert.Equal(2, XDocument.Parse(content).Descendants("TableDataSource").Count());
        }
    }

    /// <summary>拒绝跨站地址、路径回退及带查询的挂载点。</summary>
    [Theory]
    [InlineData("//other.example")]
    [InlineData("/report/../escape")]
    [InlineData("/report?test")]
    [InlineData("/report/")]
    [InlineData("report")]
    public void RejectInvalidDesignerPath(string path)
    {
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddFastReport(path));
    }

    /// <summary>加载宿主授权的本地模板并绑定 ADO 数据集。</summary>
    private static WebReport Create(DataSet data)
    {
        var web = new WebReport();
        web.Report.Load(Path.Combine(AppContext.BaseDirectory, "report.frx"));
        web.Report.RegisterData(data, "ds");
        web.Report.SetParameterValue("FontName", "Arial");
        return web;
    }

    /// <summary>构造有重复行及跨表同名字段的业务数据。</summary>
    private static DataSet Tables(int count)
    {
        var data = new DataSet();
        var orders = data.Tables.Add("订单");
        orders.Columns.Add("编号");
        orders.Columns.Add("名称");
        for (int i = 0; i < count; i++) orders.Rows.Add("A001", "A001");
        var shops = data.Tables.Add("门店");
        shops.Columns.Add("名称");
        shops.Rows.Add("West");
        return data;
    }
}

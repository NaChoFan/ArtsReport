using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Demo.Web;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Integration.Tests.Examples;

/// <summary>从浏览器能看到的示例清单出发，实际运行每个入口并检查输出内容。</summary>
public sealed class FeatureExampleTests
{
    /// <summary>只允许固定示例，检查 31 种导出、主从行归属、分组金额和嵌入源码。</summary>
    /// <returns>所有 HTTP 请求和结果回读完成的任务。</returns>
    [Fact]
    public async Task AllListedExamplesProduceExpectedFiles()
    {
        await using var app = WebDemo.Build(["--urls", "http://127.0.0.1:0"]);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var denied = await client.PostAsync("/api/features/sales.pdf", null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        client.DefaultRequestHeaders.Add("X-ArtsReport-Demo", "1");
        using var unknown = await client.PostAsync("/api/features/print", null);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        using var viewer = await client.PostAsync("/api/viewer", null);
        string interactive = await viewer.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        Assert.Contains("ar-search", interactive);
        Assert.Contains("ar-zoom-in", interactive);
        Assert.Contains("ar-outline", interactive);
        Assert.Contains("杭州门店", interactive);

        var files = new Dictionary<string, byte[]>();
        foreach (var item in await client.GetFromJsonAsync<JsonElement[]>("/api/features") ?? [])
        {
            string name = item.GetProperty("fileName").GetString()!;
            string code = item.GetProperty("source").GetString()!;
            Assert.Contains($"class {item.GetProperty("sourceName").GetString()}", code);
            Assert.Contains("/// <summary>", code);
            using var response = await client.PostAsync($"/api/features/{name}", null);
            byte[] bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.True(response.IsSuccessStatusCode, $"{name} 生成失败，{Encoding.UTF8.GetString(bytes.AsSpan(0, Math.Min(300, bytes.Length)))}");
            Assert.NotEmpty(bytes);
            files.Add(name, bytes);
        }

        foreach (var format in Enum.GetValues<RenderFormat>())
            Assert.Contains($"sales.{format.ToString().ToLowerInvariant()}", files.Keys);
        Assert.True(files["sales.png"].AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }));
        Assert.True(files["sales.jpeg"].AsSpan().StartsWith(new byte[] { 0xFF, 0xD8 }));
        Assert.True(files["sales.bmp"].AsSpan().StartsWith("BM"u8));
        Assert.True(files["sales.tiff"].AsSpan().StartsWith(new byte[] { 73, 73, 42, 0 }));
        Assert.True(files["sales.webp"].AsSpan(8).StartsWith("WEBP"u8));
        using var rows = JsonDocument.Parse(files["sales.json"]);
        Assert.Equal("ArtsReport.Data", rows.RootElement.GetProperty("format").GetString());
        Assert.Contains("笔记本", rows.RootElement.GetProperty("pages").GetRawText());
        Assert.True(files["snapshot.pdf"].AsSpan().StartsWith("%PDF-"u8));
        Assert.Contains("/Encrypt", Encoding.Latin1.GetString(files["protected.pdf"]));
        Assert.Contains("/Outlines", Encoding.Latin1.GetString(files["bookmarks.pdf"]));
        Assert.Contains("/Count 2", Encoding.Latin1.GetString(files["combined.pdf"]));
        using var workbook = new ZipArchive(new MemoryStream(files["frozen.xlsx"]));
        using var sheet = new StreamReader(workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        Assert.Contains("frozen", await sheet.ReadToEndAsync());
        using var converted = await Report.FromStreamAsync(new MemoryStream(files["converted.artsreport.xml"]), "sales.artsreport.xml");
        Assert.NotNull(converted.GetDataSource("Items"));
        using var edited = await Report.FromStringAsync(Encoding.UTF8.GetString(files["edited.artsreport.json"]));
        Assert.True(Assert.IsType<TextObject>(edited.FindObject("Caption")).Bold);

        VerifySalesDetails(files.Where(pair => pair.Key.EndsWith(".html", StringComparison.Ordinal) || pair.Key.EndsWith(".txt", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => Encoding.UTF8.GetString(pair.Value)));
    }

    /// <summary>检查真实业务结果，防止示例虽然生成文件，却漏掉明细或重复汇总。</summary>
    /// <param name="files">按示例输出名索引的内容。</param>
    private static void VerifySalesDetails(Dictionary<string, string> files)
    {
        string orders = files["customers.html"];
        int second = orders.IndexOf("杭州门店", StringComparison.Ordinal);
        Assert.True(second > 0);
        Assert.Contains("AR-001", orders[..second]);
        Assert.Contains("AR-003", orders[..second]);
        Assert.DoesNotContain("AR-002", orders[..second]);
        Assert.Contains("AR-002", orders[second..]);
        Assert.DoesNotContain("AR-003", orders[second..]);
        Assert.Contains("本组小计 45", files["groups.html"]);
        Assert.Contains("本组小计 12", files["groups.html"]);
        Assert.DoesNotContain("退单", files["groups.html"]);
        Assert.Contains("112.00", files["matrix.html"]);
        Assert.Contains("签收人", files["receipt.html"]);
        Assert.Contains("修正后的商品", files["retry.html"]);
        Assert.Contains("第 3 / 3 页", files["multipage.html"]);
        Assert.Contains("24.0", files["discount.html"]);
        Assert.Contains("笔记本", files["filtered.html"]);
        Assert.DoesNotContain("签字笔", files["filtered.html"]);
        foreach (string channel in new[] { "门店", "仓库", "网店", "收银台" })
            Assert.Contains(channel, files["channels.html"]);
        foreach (var kind in Enum.GetValues<ChartKind>()) Assert.Contains(kind.ToString(), files["charts.html"]);
        foreach (var kind in Enum.GetValues<BarcodeKind>()) Assert.Contains(kind.ToString(), files["codes.html"]);
        Assert.Contains("未调用系统打印", files["print-check.txt"]);
        Assert.Contains("/Pages/0/Bands/0/Components/0", files["diagnosis.txt"]);
        Assert.Contains("模拟 Webhook", files["delivery.txt"]);
    }
}

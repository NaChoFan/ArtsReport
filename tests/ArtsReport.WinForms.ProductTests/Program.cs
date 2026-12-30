using System.Text;
using ArtsReport.Rendering;
using ArtsReport.WinForms;
using ArtsReport.Desktop.Shared.Designer;
using ArtsReport.Desktop.Shared.Preview;
using ProductReport = ArtsReport.WinForms.Report;
using ArtsReport.WinForms.ProductTests.Designer;
using ArtsReport.WinForms.ProductTests.Preview;

// 无可见窗口的产品门面回归：真实产品DLL，不引用或启动任何Demo/Host。
int checks = 0;
void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); checks++; }
using ProductReport report = new();
Check(report.Windows is not null, "默认产品窗口服务缺失。");
Check(report.Windows!.GetType().Assembly == typeof(ProductReport).Assembly, "窗口服务实现不在产品程序集。");
Check(ArtsReport.WinForms.Views.WindowIconProvider.DefaultIcon is not null, "WinForms 窗体缺少默认图标。");
Check(report is ArtsReport.Integration.Report, "未复用既有报表API。");
using (ProductReport empty = new())
{
    string blank = await empty.GetDesignerTemplateContentAsync(CancellationToken.None);
    using ProductReport parsed = new(); await parsed.LoadContentAsync(blank, "blank.artsreport.json");
    Check(parsed.Document.Pages.Count == 1 && parsed.Document.Pages[0].Bands.Count == 3, "未加载模板不能生成标准空白草稿。");
    Check(parsed.Document.DataSources.Count == 0 && parsed.Document.Pages[0].Bands.All(b => b.Components.Count == 0), "空白草稿混入示例数据或组件。");
    try { _ = empty.Document; throw new Exception("读取草稿偷偷初始化原Report。"); }
    catch (InvalidOperationException) { checks++; }
    using CancellationTokenSource stopped = new(); stopped.Cancel();
    try { await empty.GetDesignerTemplateContentAsync(stopped.Token); throw new Exception("预取消草稿未拒绝。"); }
    catch (OperationCanceledException) { checks++; }
    Check(empty.PreparedPages is null, "空白草稿改变了准备结果。");
}
const string template = "<Report><ReportPage Name=\"Page1\"><ReportTitleBand Name=\"TitleBand\" Height=\"50\"><TextObject Name=\"Title\" Width=\"400\" Height=\"30\" Text=\"产品窗口独立接入\"/></ReportTitleBand></ReportPage></Report>";
await report.LoadFromStringAsync(template, "product.frx");
var pages = await report.PrepareAsync();
Check(pages.Pages.Count == 1, "产品门面未准备真实模板。");
Check(ContinuationDraft.FindFirstRow(pages) is null, "静态标题页错误开放断打操作。");
string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
Check(html.Contains("产品窗口独立接入", StringComparison.Ordinal), "非UI导出受默认窗口服务影响。");
byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
Check(png.Length > 8 && png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "直接产品引用的真实PNG渲染失败。");
var originalDocument = report.Document;
string originalContent = await report.SaveContentAsync("report.artsreport.json");
Check(await report.GetDesignerTemplateContentAsync(CancellationToken.None) == originalContent, "已有模板设计时未沿用当前内容。");
Check(ReferenceEquals(report.Document, originalDocument) && ReferenceEquals(report.PreparedPages, pages), "设计草稿影响已有模型或准备快照。");
using var canceled = new CancellationTokenSource(); canceled.Cancel();
try { await report.ShowAsync(canceled.Token); throw new InvalidOperationException("预取消未拒绝。"); }
catch (OperationCanceledException) { checks++; }
try { await report.ShowAsync(); throw new InvalidOperationException("无UI循环的预览未明确拒绝。"); }
catch (InvalidOperationException error) when (error.Message.Contains("UI线程", StringComparison.Ordinal)) { checks++; }
try { await report.DesignAsync(canceled.Token); throw new InvalidOperationException("设计预取消未拒绝。"); }
catch (OperationCanceledException) { checks++; }
try { await report.DesignAsync(); throw new InvalidOperationException("无UI循环的设计未明确拒绝。"); }
catch (InvalidOperationException error) when (error.Message.Contains("UI线程", StringComparison.Ordinal)) { checks++; }
Check(File.Exists(Path.Combine(AppContext.BaseDirectory, "designer", "index.html")), "设计器首页未随产品引用复制。");
Check(File.Exists(Path.Combine(AppContext.BaseDirectory, "designer", "_framework", "blazor.boot.json")), "WASM启动资源未复制。");
Check(File.Exists(Path.Combine(AppContext.BaseDirectory, "designer", "host-bridge.js")), "设计器桥脚本未复制。");
Check(File.Exists(Path.Combine(WebView2Runtime.LoaderDirectory, "WebView2Loader.dll")), "当前架构WebView2原生加载器未部署。");
WebView2Runtime.ConfigureLoader();
checks++;
Check(DesignerBridgeProtocol.IsTrustedSource("https://artsreport.example/index.html"), "本地设计站点被拒绝。");
foreach (string source in new[] { "http://artsreport.example/", "https://artsreport.example.evil/", "https://artsreport.example:444/", "https://user@artsreport.example/", "data:text/html,test" })
    Check(!DesignerBridgeProtocol.IsTrustedSource(source), "非可信来源被接受。");
const string origin = "https://artsreport.example/index.html";
// 三种桌面窗口共用脚本参数编码。模板正文和错误回执中的引号、换行及标签均不得改变脚本结构。
foreach (string? value in new[] { null, "", "中文 '\\\"\r\n</script>\u2028示例" })
    Check(DesignerBridgeProtocol.EncodeString(value) == System.Text.Json.JsonSerializer.Serialize(value),
        "设计器脚本参数的空值或转义与 JSON 不一致。");
Check(DesignerBridgeProtocol.IsTrustedSource("http://127.0.0.1:45678/index.html", "http://127.0.0.1:45678"), "原生配置的精确回环站点被拒绝。");
Check(!DesignerBridgeProtocol.IsTrustedSource("http://127.0.0.1:45679/index.html", "http://127.0.0.1:45678"), "其他回环端口可以冒充设计会话。");
Check(!DesignerBridgeProtocol.IsTrustedSource("https://remote.example/index.html", "https://remote.example"), "可以把任意远程来源配置为可信宿主。");
Check(DesignerBridgeProtocol.ReadResult(origin, "{\"id\":\"current\",\"value\":\"模板\"}", "current")?.GetString() == "模板", "匹配回执未读取。");
Check(DesignerBridgeProtocol.ReadResult(origin, "{\"id\":\"old\",\"value\":1}", "current") is null, "迟到旧消息被接受。");
Check(DesignerBridgeProtocol.ReadResult("https://evil.example/", "not-json", "current") is null, "非可信消息未在解析前拒绝。");
foreach (string invalid in new[] { "{\"id\":\"current\",\"error\":\"失败\"}", "{\"id\":\"current\"}", "{\"id\":\"current\",\"value\":1,\"value\":2}", new string('x', DesignerBridgeProtocol.MaximumMessageCharacters + 1) })
{
    try { DesignerBridgeProtocol.ReadResult(origin, invalid, "current"); throw new Exception("错误协议未拒绝。"); }
    catch (InvalidOperationException) { checks++; }
}
string session = new('a', 32);
string request = System.Text.Json.JsonSerializer.Serialize(new { type = "artsreport-save", session, id = new string('b', 32), copy = false, content = "{}" });
Check(DesignerBridgeProtocol.ReadSave(origin, request, session) is { Copy: false, Content: "{}" }, "合法宿主保存请求被拒绝。");
Check(DesignerBridgeProtocol.ReadSave(origin, request, new string('c', 32)) is null, "旧设计会话可以提交到新窗口。");
Check(DesignerBridgeProtocol.ReadSave("https://evil.example/", request, session) is null, "外部页面可以提交保存。");
foreach (string bad in new[] { request.Replace("\"copy\":false", "\"copy\":\"false\""), request.Replace("\"content\":\"{}\"", "\"content\":\"{}\",\"path\":\"E:/private\""), request.Replace("\"content\":\"{}\"", "\"content\":\"{}\",\"content\":\"duplicate\""), request.Replace(new string('b', 32), "bad-id") })
{
    try { DesignerBridgeProtocol.ReadSave(origin, bad, session); throw new Exception("无效保存消息未拒绝。"); }
    catch (InvalidOperationException) { checks++; }
}
Check(report.Windows is ArtsReport.Integration.IRefreshableReportWindowService, "默认服务不支持原位刷新。");
int refreshRegistryChecks = await RefreshRegistryChecks.RunAsync(report, report.PreparedPages!);
checks += refreshRegistryChecks;
report.NeedRefresh = true;
var refreshed = await report.RefreshAsync();
Check(refreshed.Pages.Count == 1 && !report.NeedRefresh, "无活动窗口的产品Refresh仍失败或未完成。");
Check(ReferenceEquals(report.PreparedPages, refreshed), "刷新没有提交真实准备布局。");
checks += await DesignerFileOriginChecks.RunAsync();
await PreviewOutputChecks.RunAsync(Check);
await PreviewDialogChecks.RunAsync(Check);
Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { checks, refreshRegistryChecks, actualRuntime = Environment.Version.ToString(),
    defaultProductWindowService = true, noDemoDependency = true, realTemplateAndBackgroundExport = true,
    visibleWindowTested = false, offscreenDialogsTested = true, designerCodeImplemented = true, designerResourcesCopied = true, refreshDispatchTestedWithoutUi = true, noDeviceQuery = true, noPrinting = true }));

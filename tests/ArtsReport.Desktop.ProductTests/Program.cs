using ArtsReport.Desktop.ProductTests.Compatibility;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArtsReport.Desktop.Runtime.Designer;
using ArtsReport.Desktop.Runtime.Preview;
using ArtsReport.DesktopHost.Protocol;
using ProductReport = ArtsReport.Wpf.Report;

// 每种页数独立进程，避免常规兼容性测试改变峰值工作集。
if (args is ["--measure-preview", "100" or "1000"])
{
    int pages = int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
    await LegacyReportChecks.RunOnStaAsync(() => FastReport.ModalDispatcher.Run(() =>
        ArtsReport.Desktop.ProductTests.Preview.PreviewPageCacheChecks.MeasureAsync(pages)));
    return;
}

// 不建立Application、WebView或可见窗口；模拟传输仍使用真实产品保存/解析逻辑。
int checks = 0;
void Check(bool value, string description) { if (!value) throw new InvalidOperationException(description); checks++; }
async Task Reject(Func<Task> action, string description)
{
    try { await action(); } catch (Exception error) when (error is InvalidOperationException or OperationCanceledException or InvalidDataException or JsonException or KeyNotFoundException) { checks++; return; }
    throw new InvalidOperationException(description);
}
using ProductReport product = new();
Check(product.Windows?.GetType().Assembly == typeof(ProductReport).Assembly, "默认窗口服务必须属于产品DLL。");
Check(product.Windows is ArtsReport.Integration.IRefreshableReportWindowService, "必须支持已有预览刷新。");
using var canceled = new CancellationTokenSource(); canceled.Cancel();
await Reject(() => product.ShowAsync(canceled.Token), "预取消应在创建窗口前拒绝。");
await Reject(() => product.DesignAsync(canceled.Token), "设计预取消应拒绝。");
await Reject(() => product.ShowAsync(), "缺少WPF应用UI线程时应明确失败。");
await Reject(() => product.DesignAsync(), "缺少WPF应用不能创建隐形Host。");

using ArtsReport.Integration.Report report = new();
int saved = 0, copies = 0; bool autoReply = true, dirty = false, acceptSave = false;
string session = ""; List<string> scripts = []; List<string> statuses = [];
string lastRequestId = "";
DesignerController? controller = null;
Task Execute(string script)
{
    scripts.Add(script);
    var enabled = Regex.Match(script, "enableSaving\\('([a-f0-9]{32})'");
    if (enabled.Success) session = enabled.Groups[1].Value;
    var request = Regex.Match(script, "post\\(\\{id:'([a-f0-9]{32})'");
    if (request.Success) lastRequestId = request.Groups[1].Value;
    if (request.Success && autoReply)
    {
        bool value = script.Contains("hasChanges()", StringComparison.Ordinal) ? dirty : !script.Contains("requestSave()", StringComparison.Ordinal) || acceptSave;
        controller!.Receive("https://artsreport.example/index.html", JsonSerializer.Serialize(new { id = lastRequestId, value }));
    }
    return Task.CompletedTask;
}
using (controller = new(report, "https://artsreport.example", "message=>post(message)", Execute,
    () => { copies++; return Task.FromResult<string?>(null); }, statuses.Add, () => saved++, default))
{
    await controller.OpenAsync();
    Check(session.Length == 32, "必须完成保存通道初始化。");
    await Reject(() => { _ = report.Document; return Task.CompletedTask; }, "打开空白设计不能提交父报表模型。");
    Check(report.PreparedPages is null, "打开设计不能暗中准备报表。");
    Check(await controller.CanCloseAsync(() => throw new Exception("无更改不应确认")), "无更改应直接关闭。");
    dirty = true;
    Check(!await controller.CanCloseAsync(() => Task.FromResult(CloseChoice.Cancel)), "取消关闭应留在编辑器。");
    Check(await controller.CanCloseAsync(() => Task.FromResult(CloseChoice.Discard)), "放弃应允许关闭。");
    Check(!await controller.CanCloseAsync(() => Task.FromResult(CloseChoice.Save)), "保存返回false不能关闭。");
    acceptSave = true;
    Check(await controller.CanCloseAsync(() => Task.FromResult(CloseChoice.Save)), "成功保存回执应允许关闭。");

    const string template = "{\"name\":\"空白设计\",\"pages\":[{\"name\":\"Page1\",\"bands\":[]}]}";
    string Send(string content, bool copy = false, string? id = null, string? key = null, string origin = "https://artsreport.example/index.html")
    {
        id ??= Guid.NewGuid().ToString("N");
        controller.Receive(origin, JsonSerializer.Serialize(new { type = "artsreport-save", session = key ?? session, id, copy, content }));
        return id;
    }
    Send(template, key: Guid.NewGuid().ToString("N"));
    Send(template, origin: "https://other.example/");
    Check(saved == 0, "未知来源/会话不能写回报表。");
    string originalId = Send(template); await controller.PendingSave;
    Check(saved == 1 && report.Document.Pages.Count == 1, "真实保存应提交父报表模型。");
    Check(scripts[^1].Contains("\"saved\"", StringComparison.Ordinal), "应返回真实saved回执。");
    var original = report.Document;
    Send(template, id: originalId); await controller.PendingSave;
    Check(saved == 1, "重复保存ID不能再次提交。");
    Send("invalid-template"); await controller.PendingSave;
    Check(saved == 1 && ReferenceEquals(original, report.Document), "保存失败应保留父报表旧模型。");
    Check(statuses.Any(text => text.Contains("保存失败", StringComparison.Ordinal)), "失败需明确提示可重试。");
    Send(template); await controller.PendingSave;
    Check(saved == 2, "失败后的新请求应允许重试。");
    original = report.Document;
    Send(template, copy: true); await controller.PendingSave;
    Check(copies == 1 && saved == 2 && ReferenceEquals(original, report.Document), "取消另存副本不能提交父模型。");
    Check(scripts[^1].Contains("\"cancelled\"", StringComparison.Ordinal), "另存取消不能冒报saved。");
    autoReply = false;
    // 回执匹配后只解析一次。重复属性必须让对应调用失败，不能取最后一个值或等待到超时。
    var duplicate = controller.CallAsync("return true;");
    controller.Receive("https://artsreport.example/index.html",
        "{\"id\":\"" + lastRequestId + "\",\"value\":true,\"value\":false}");
    try
    {
        await duplicate.WaitAsync(TimeSpan.FromSeconds(5));
        throw new Exception("已匹配的回执接受了重复属性。");
    }
    catch (InvalidOperationException error) when (error.Message.Contains("重复字段", StringComparison.Ordinal)) { checks++; }

    // Receive 返回时消息文档已释放，调用方仍须能读取独立的嵌套结果。
    var resultTask = controller.CallAsync("return { pages: [1, 2] };");
    controller.Receive("https://artsreport.example/index.html",
        JsonSerializer.Serialize(new { id = lastRequestId, value = new { pages = new[] { 1, 2 } } }));
    var reply = await resultTask.WaitAsync(TimeSpan.FromSeconds(5));
    Check(reply.GetProperty("pages")[1].GetInt32() == 2, "回执结果未独立于已释放的消息文档。");

    Task pending = controller.CallAsync("return true;"); controller.Cancel();
    await Reject(() => pending, "取消必须释放待回执调用。");
    Send(template); await controller.PendingSave;
    Check(saved == 2, "取消后晚到消息不能提交模型。");
}

// 超限必须在向网页发送任何内容前确认，选择无数据设计时只传字段字典，不上传截短的样本。
using (var largeDataReport = await ArtsReport.Integration.Report.FromStringAsync("""{"pages":[{}]}"""))
using (var rows = new System.Data.DataTable("Rows"))
{
    rows.Columns.Add("ProductName");
    for (int i = 0; i < 1001; i++) rows.Rows.Add("DO_NOT_SEND_THIS_ROW");
    largeDataReport.RegisterData(rows, "Rows");
    largeDataReport.Document.DataSources.Single().Enabled = true;
    scripts.Clear();
    autoReply = true;
    using (controller = new(largeDataReport, "https://artsreport.example", "message=>post(message)", Execute,
        () => Task.FromResult<string?>(null), statuses.Add, () => saved++, default))
    {
        Check(!await controller.OpenAsync(_ => Task.FromResult(false)), "拒绝仅编辑时应终止打开。");
        Check(scripts.Count == 0, "拒绝时不可发送模板和保存授权。");
        Check(await controller.OpenAsync(_ => Task.FromResult(true)), "同意仅编辑后应能打开。");
        Check(scripts.Count == 2 && scripts[0].Contains("artsReportHost.open(", StringComparison.Ordinal)
            && scripts[0].Contains("ProductName", StringComparison.Ordinal), "仅编辑应保留字段字典并启用保存。");
        Check(!scripts.Any(script => script.Contains("DO_NOT_SEND_THIS_ROW", StringComparison.Ordinal)),
            "超限时不能向设计器传递截短的业务记录。");
    }
}

// 通过真实共享控制器验证原生端只发一次配对打开，不分两步获取别的文档scope。
using (ArtsReport.Integration.Report paired = await ArtsReport.Integration.Report.FromStringAsync("{\"pages\":[{}]}"))
{
    await paired.SetDesignerPreviewDataAsync("{\"version\":1,\"dataSources\":{}}");
    scripts.Clear(); autoReply = true;
    using (controller = new(paired, "https://artsreport.example", "message=>post(message)", Execute,
        () => Task.FromResult<string?>(null), statuses.Add, () => saved++, default))
    {
        await controller.OpenAsync();
        Check(scripts.Count == 2, "配对打开与启用保存应各一次。");
        Check(scripts[0].Contains("artsReportHost.openWithPreviewData(", StringComparison.Ordinal), "必须使用原子模板/数据入口。");
        Check(!scripts.Any(script => script.Contains("getPreviewDataScope", StringComparison.Ordinal)), "不得为旧数据重新获取新文档scope。");
    }
    paired.Document.DataSources.Add(new() { Name = "Missing", Enabled = true });
    scripts.Clear();
    using (controller = new(paired, "https://artsreport.example", "message=>post(message)", Execute,
        () => Task.FromResult<string?>(null), statuses.Add, () => saved++, default))
    {
        await Reject(() => controller.OpenAsync(), "失效授权应阻止初始化。");
        Check(scripts.Count == 0, "失效数据不发送模板或启用保存，也不回退默认open。");
    }
}

foreach (string invalid in new[] { "{\"version\":2}", "{\"version\":1,\"version\":1}", "{\"version\":1,\"path\":\"x\"}", "[]" })
    await Reject(() => { using var parsed = HostProtocol.Parse(invalid); HostProtocol.RequireFields(parsed.RootElement, "version"); return Task.CompletedTask; }, "必须拒绝错误版本、重复和未知字段。");
foreach (string file in new[] { "../x.json", "C:\\x.json", "x.exe", "" })
    await Reject(async () => { using var parsed = HostProtocol.Parse(JsonSerializer.Serialize(new { version = 1, templateFileName = file, template = "{}" })); await HostProtocol.LoadAsync(report, parsed.RootElement, false, default); }, "不接受模板路径或其他扩展名。");
using (var blank = HostProtocol.Parse("{\"version\":1}"))
{
    using ArtsReport.Integration.Report empty = new();
    await HostProtocol.LoadAsync(empty, blank.RootElement, true, default);
    await Reject(() => { _ = empty.Document; return Task.CompletedTask; }, "空白请求不能暗中提交模型。");
    await Reject(() => HostProtocol.LoadAsync(empty, blank.RootElement, false, default), "预览必须提供模板。");
}
// 原生窗口的业务数据和 F5 样本各自授权。用同一实例再次加载，确认不会继承上一次预览权限。
using (var nativePreview = new ProductReport())
{
    const string template = """
        {"parameters":[{"name":"Caption","defaultValue":"销售清单"}],"pages":[{}],
         "dataSources":[{"name":"Items","kind":"Object","enabled":true,"fields":[{"name":"Name","dataType":"String"}]}]}
        """;
    var data = new { Items = new[] { new { Name = "精装笔记本" } } };
    var request = new Dictionary<string, object>
    {
        ["version"] = 1, ["templateFileName"] = "sales.json", ["template"] = template,
        ["data"] = data, ["parameters"] = new { Caption = "仅运行期使用" }, ["useDataForDesigner"] = true
    };
    using var authorized = HostProtocol.Parse(JsonSerializer.Serialize(request));
    await Reject(() => HostProtocol.LoadAsync(nativePreview, authorized.RootElement, false, default), "非设计入口不接受设计样本授权。");
    await HostProtocol.LoadAsync(nativePreview, authorized.RootElement, true, default);
    var input = await nativePreview.GetDesignerInputAsync(default);
    using var preview = JsonDocument.Parse(input.PreviewDataContent ?? throw new InvalidOperationException("授权的样本没有进入设计器。"));
    Check(preview.RootElement.GetProperty("dataSources").GetProperty("Items")[0].GetProperty("Name").GetString() == "精装笔记本",
        "F5 必须接收原生客户端提供的 Items 行。");
    Check(!preview.RootElement.TryGetProperty("parameters", out _) && Equals(nativePreview.GetParameterValue("Caption"), "仅运行期使用"),
        "设计样本只授权数据行，不能转发宿主运行参数。");
    Check((await nativePreview.GetDesignerTemplateContentAsync(default)) == input.TemplateContent, "样本不得修改模板正文。");

    request["useDataForDesigner"] = false;
    await HostProtocol.LoadAsync(nativePreview, JsonSerializer.SerializeToElement(request), true, default);
    Check((await nativePreview.GetDesignerInputAsync(default)).PreviewDataContent is null, "显式关闭后不得沿用旧样本。");
    request.Remove("useDataForDesigner");
    await HostProtocol.LoadAsync(nativePreview, JsonSerializer.SerializeToElement(request), true, default);
    Check((await nativePreview.GetDesignerInputAsync(default)).PreviewDataContent is null, "旧版 Design 调用不会自动分享业务数据。");

    request["useDataForDesigner"] = "true";
    await Reject(() => HostProtocol.LoadAsync(nativePreview, JsonSerializer.SerializeToElement(request), true, default), "授权必须为布尔值。");
    request["useDataForDesigner"] = true;
    request.Remove("data");
    await Reject(() => HostProtocol.LoadAsync(nativePreview, JsonSerializer.SerializeToElement(request), true, default), "不得在没有 data 的情况下启用预览。");
    request["data"] = new { Other = data.Items };
    try
    {
        await HostProtocol.LoadAsync(nativePreview, JsonSerializer.SerializeToElement(request), true, default);
        throw new InvalidOperationException("未声明的数据源不能授权给设计器。");
    }
    catch (ArtsReport.Data.ReportDataSourceException) { checks++; }
    await Reject(() => HostProtocol.LoadAsync(nativePreview, JsonSerializer.SerializeToElement(new { version = 1, data, useDataForDesigner = true }), true, default),
        "空白设计不得借用先前模板的授权。");
}
using (MemoryStream framed = new(Encoding.UTF8.GetBytes("{\"version\":1}\n")))
    Check(HostProtocol.ReadFrame(framed) == "{\"version\":1}" && HostProtocol.ReadFrame(framed) is null, "帧与正常EOF应分离。");
await Reject(() => { using MemoryStream partial = new(Encoding.UTF8.GetBytes("{}")); HostProtocol.ReadFrame(partial); return Task.CompletedTask; }, "EOF不能冒充完整帧。");
try { using MemoryStream invalidUtf8 = new([0xff, 10]); HostProtocol.ReadFrame(invalidUtf8); throw new Exception("非法UTF8未拒绝"); }
catch (DecoderFallbackException) { checks++; }
// 保存事实独立于结束状态，覆盖不能通过UI故障注入执行的清理/序列化边界。
foreach(string state in new[]{"completed","canceled","failed"})
{
    var outcome=await WindowOutcome.CaptureAsync(true,state,state=="failed"?"模拟窗口失败":null,()=>Task.FromResult("saved-template"));
    Check(outcome.Saved&&outcome.Template=="saved-template","已接受的模板不能因结束状态丢失。");
    if(state=="completed")outcome.Fail("模拟清理失败");
    Check(outcome.Write(_=>{})==(state=="canceled"?3:1),"最终状态必须对应实际退出码。");
}
var serializationFailure=await WindowOutcome.CaptureAsync(true,"completed",null,()=>Task.FromException<string>(new IOException("模拟序列化失败")));
Check(serializationFailure.Saved&&serializationFailure.TemplateUnavailable&&serializationFailure.State=="failed","序列化失败必须保留已保存事实并标记无法回传。");
var oversized=await WindowOutcome.CaptureAsync(true,"completed",null,()=>Task.FromResult("large-template"));
int writes=0;int exit=oversized.Write(_=>{if(writes++==0)throw new InvalidDataException("模拟响应超限");});
Check(writes==2&&exit==1&&oversized.Saved&&oversized.Template is null&&oversized.TemplateUnavailable,"响应超限必须保留保存事实，不能伪造可用模板。");
foreach(string input in new[]{"", "{\"version\":1,\"command\":\"cancel\"}\n", "{\"version\":1,\"command\":\"other\"}\n", "{\"version\":1,\"command\":\"cancel\",\"command\":\"cancel\"}\n", "bad\n"})
{
    using var stop=new CancellationTokenSource();WindowControl control=new(stop);
    using MemoryStream stream=new(Encoding.UTF8.GetBytes(input));control.Read(stream);
    bool valid=input.Contains("cancel",StringComparison.Ordinal)&&!input.Contains("other",StringComparison.Ordinal)&&input.Count(c=>c==':')==2;
    Check(stop.IsCancellationRequested==(input.Length>0),"正常EOF不能触发取消，控制帧必须结束等待。");
    Check((control.Failure is null)==(input.Length==0||valid),"损坏控制流不能冒充合法取消。");
}
foreach(string request in new[]{
    "{\"version\":1,\"data\":{\"Unused\":[42]}}",
    "{\"version\":1,\"data\":{\"Unused\":[{\"Nested\":{}}]}}",
    "{\"version\":1,\"data\":{\"Items\":[],\"items\":[]}}",
    "{\"version\":1,\"data\":{\"Unused\":[{\"Name\":1,\"name\":2}]}}",
    "{\"version\":1,\"parameters\":{\"Caption\":1,\"caption\":2}}"})
    await Reject(async()=>{using var parsed=HostProtocol.Parse(request);await HostProtocol.LoadAsync(report,parsed.RootElement,true,default);},"未使用源和大小写歧义同样必须预检。");
var layout=await report.PrepareAsync();
checks+=await ArtsReport.WinForms.ProductTests.Preview.RefreshRegistryChecks.RunAsync(report,layout);
using(PreviewSession previewSession=new(default,async(_,token)=>{await Task.Delay(Timeout.Infinite,token);}))
{
    var pending=previewSession.ReplaceAsync(layout,default);previewSession.Close();await previewSession.DrainAsync();
    Check(pending.IsCanceled,"关窗必须取消已开始刷新并等待结束。");
    await previewSession.ReplaceAsync(layout,default);checks++;
}
// 设计器保存必须已经落盘，释放对象后仍能重开；JSON/XML/FRX均回原路径。
string persistenceRoot=Path.Combine(AppContext.BaseDirectory,"ReportTemp","verification-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(persistenceRoot);
List<string> generated=[];
if(report.FileName is { } previousGenerated)generated.Add(previousGenerated);
try
{
    const string content="{\"name\":\"文件持久化验证\",\"pages\":[{\"name\":\"Page1\",\"bands\":[]}]}";
    string freshPath;
    using(var fresh=new ProductReport())
    {
        freshPath=await fresh.SaveDesignerContentAsync(content,default);generated.Add(freshPath);
        Check(Path.GetDirectoryName(freshPath)==Path.Combine(AppContext.BaseDirectory,"ReportTemp"),"新模板没有进入程序ReportTemp。");
        Check(fresh.FileName==freshPath&&File.Exists(freshPath),"保存成功回执之前必须落盘并记录路径。");
        Check(await fresh.SaveDesignerContentAsync(content.Replace("文件持久化验证","再次保存",StringComparison.Ordinal),default)==freshPath,"连续保存生成了不同文件。");
    }
    using(var reopened=new ProductReport()){await reopened.LoadAsync(freshPath);Check(reopened.Document.Name=="再次保存","释放设计对象后文件内容丢失。");}
    using(var nativeClient=new ProductReport())
    {
        string target=Path.Combine(persistenceRoot,"native-client.xml");
        using var request=HostProtocol.Parse(JsonSerializer.Serialize(new {version=1,savePath=target}));
        await HostProtocol.LoadAsync(nativeClient,request.RootElement,true,default);
        await nativeClient.SaveDesignerContentAsync(content,default);
        Check(nativeClient.FileName==target&&File.Exists(target),"原生客户端授权的保存路径未用于实际文件写入。");
    }
    foreach(string extension in new[]{"json","xml","frx"})
    {
        string path=Path.Combine(persistenceRoot,"original."+extension);
        using(var original=new ProductReport()){await original.LoadContentAsync(content,"x.json");await original.SaveAsync(path);}
        using(var editing=new ProductReport())
        {
            await editing.LoadAsync(path);Check(editing.FileName==path,"加载文件没有保留原路径。");
            await editing.SaveDesignerContentAsync(content.Replace("文件持久化验证","原格式更新",StringComparison.Ordinal),default);
            Check(editing.FileName==path,"已有模板保存没有使用原文件路径。");
            string before=await File.ReadAllTextAsync(path);var document=editing.Document;
            bool rejected=false;
            try{await editing.SaveDesignerContentAsync("bad",default);}catch(Exception){rejected=true;}
            Check(rejected,"非法模板未拒绝");
            Check(await File.ReadAllTextAsync(path)==before&&ReferenceEquals(document,editing.Document),"保存失败改坏了原文件或内存模型。");
            string blocked=Path.Combine(persistenceRoot,"blocker");await File.WriteAllTextAsync(blocked,"block");
            editing.FileName=Path.Combine(blocked,"child.json");
            try{await editing.SaveDesignerContentAsync(content,default);throw new Exception("不可写路径未拒绝");}catch(IOException){ }
            Check(await File.ReadAllTextAsync(path)==before&&ReferenceEquals(document,editing.Document),"写文件失败仍提交了模型。");
            editing.FileName=path;
            try{await editing.SaveDesignerContentAsync(content,canceled.Token);throw new Exception("预取消未拒绝");}catch(OperationCanceledException){ }
            Check(await File.ReadAllTextAsync(path)==before,"预取消仍覆盖原模板。");
        }
        using(var reopened=new ProductReport()){await reopened.LoadAsync(path);Check(reopened.Document.Name=="原格式更新","关窗后原格式文件不能重开。");}
    }
}
finally
{
    foreach(string path in generated)if(File.Exists(path))File.Delete(path);
    foreach(string path in Directory.GetFiles(persistenceRoot))File.Delete(path);
    Directory.Delete(persistenceRoot);
}
await LegacyDesignerChecks.RunAsync();
await LegacyReportChecks.RunAsync();
Console.WriteLine($"PASS: {checks}项原有检查及 WPF 同步兼容、设计保存、导出和打印回执检查，进程 {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}。未显示窗口或访问打印设备。");

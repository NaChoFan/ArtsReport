using ArtsReport.Integration;

// 普通DLL后台刷新：不启动本地服务、窗口、打印或业务数据库连接。
const string template = """
    {"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"bands":[
      {"kind":"Data","height":12,"dataSourceName":"Items","components":[
        {"$type":"text","width":60,"height":10,"expression":"[Fields.Name]"}]}]}]}
    """;
using Report report = await Report.FromStringAsync(template);
report.RegisterJsonData("Items", """[{"Name":"旧合成数据"}]""");
await report.PrepareAsync();

// 真实业务中由宿主传入新的脱敏DTO/JSON；设置标志只是请求，不会自动取数。
report.RegisterJsonData("Items", """[{"Name":"新合成数据"}]""");
report.NeedRefresh = true;
await report.RefreshAsync();
if (report.NeedRefresh || !report.IsPrepared) throw new InvalidOperationException("后台刷新没有完成。");
Console.WriteLine("当前数据已重新准备，可用RenderPreparedAsync/PrintPreparedAsync消费同一批页面。");

// 桌面宿主注入IRefreshableReportWindowService后，同一方法会原位替换已打开的预览。
// WPF/Avalonia完整接线及按钮在demo中；旧窗口适配器会在取数前明确拒绝刷新。

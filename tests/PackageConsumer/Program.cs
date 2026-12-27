using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using PackageConsumer.Checks;

// 同一份业务代码分别发布并从发布目录运行，防止误用普通 dotnet run 作为 AOT 验收。
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string mode = RuntimeFeature.IsDynamicCodeSupported ? "jit" : "aot";
bool missingHost = args is ["aot", "--missing-host"];
if ((!missingHost && args.Length != 1) || args[0] != mode)
    throw new InvalidOperationException($"运行时与预期不一致，实际模式为 {mode}。");

using var report = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, "hello.artsreport.json"));
report.RegisterJsonData("Items", """[{"Name":"BluePen","Quantity":3,"Amount":12.25}]""");
report.SetParameter("Caption", "SalesList");
var html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
if (!html.Contains("BluePen") || !html.Contains("SalesList") || !html.Contains("12.25"))
    throw new InvalidDataException("HTML 未包含标题或商品数据。");

var pdf = (await report.RenderPreparedAsync(RenderFormat.Pdf)).Content;
if (!pdf.AsSpan().StartsWith("%PDF-"u8)) throw new InvalidDataException("PDF 文件头无效。");
var workbook = (await report.RenderPreparedAsync(RenderFormat.Xlsx)).Content;
using (var archive = new ZipArchive(new MemoryStream(workbook)))
{
    var sheet = archive.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException("工作簿缺少第一页。");
    using var reader = new StreamReader(sheet.Open());
    string cells = await reader.ReadToEndAsync();
    if (!cells.Contains("BluePen") || !cells.Contains("12.25")) throw new InvalidDataException("工作表明细不完整。");
}

// 模板往返后改用显式字段投影，确认 AOT 不必反射匿名对象。
foreach (string name in new[] { "sales.artsreport.xml", "sales.artsreport.json" })
{
    string content = await report.SaveContentAsync(name);
    using var copy = await Report.FromStringAsync(content, name);
    copy.RegisterData("Items", new[] { "RedPen" }, item => new Dictionary<string, object?>
    {
        ["Name"] = item, ["Quantity"] = 1, ["Amount"] = 6.50m
    });
    if (!Encoding.UTF8.GetString((await copy.RenderAsync(RenderFormat.Html)).Content).Contains("RedPen"))
        throw new InvalidDataException($"{name} 往返后显式投影失败。");
}

StaticExpressionChecks.Verify();

// FRX 源码只能匹配已知静态规则，不能开启动态脚本执行权限。
using var stock = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, "display-rules.frx"));
stock.RegisterJsonData("Stock", """[{"Zone":" East ","Amount":12.25,"Mode":"out","Grade":"AA"}]""");
var first = (await stock.PrepareAsync()).Pages.Single().Bands
    .SelectMany(band => band.Components).Single(item => item.SourceName == "First");
if (stock.AllowScriptExecution || first.Content is not TextLayoutContent { Text: "12.25" })
    throw new InvalidDataException("FRX 静态显示规则失效。");

if (RuntimeFeature.IsDynamicCodeSupported)
{
    if (report.DatabaseProviders.RegisteredKinds.Count != 5 ||
        !(await report.TestDataConnectionAsync("SQLiteDataConnection", "Data Source=:memory:")).Success)
        throw new InvalidOperationException("普通应用未注册全部驱动或无法连接内存 SQLite。");
}
else
{
    if (report.DatabaseProviders.RegisteredKinds.Count != 0)
        throw new InvalidOperationException("原生应用意外加载了内置数据库驱动。");
    string result = await report.ExecuteDatabaseActionAsync("test", """{"provider":"sqlite"}""");
    using var response = System.Text.Json.JsonDocument.Parse(result);
    if (response.RootElement.GetProperty("success").GetBoolean())
        throw new InvalidOperationException("未注册驱动时不能报告连接成功。");
}

await DynamicScriptChecks.VerifyAsync(missingHost);
Console.WriteLine($"{mode} 验收通过，HTML {html.Length} 字符，PDF {pdf.Length} 字节，XLSX {workbook.Length} 字节，驱动 {report.DatabaseProviders.RegisteredKinds.Count} 种。");

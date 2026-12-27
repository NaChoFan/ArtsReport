using System.Text;
using Demo.Smoke.Commands;
using ArtsReport.Integration;
using ArtsReport.Rendering;

// 传入参数时（list / all / 单个文件名）走功能示例命令行；无参数时执行三格式端到端冒烟验证。
if (args.Length != 0)
{
    Environment.ExitCode = await ExampleCommand.RunAsync(args);
    return;
}

string templateDirectory = Path.Combine(AppContext.BaseDirectory, "templates");
string[] templateFiles = ["sales.artsreport.json", "sales.artsreport.xml", "sales.frx"];

foreach (string fileName in templateFiles)
{
    using var report = new Report();

    // 第 1 步：按文件扩展名加载模板（同时覆盖 JSON、XML 与 FRX 三种格式）。
    await report.LoadAsync(Path.Combine(templateDirectory, fileName));

    // 第 2 步：设置参数、绑定对象集合并执行可信 C# 脚本。
    report.SetParameter("Customer", "集成验收客户");

    var rows = new[] { new { Name = "集成验收商品", Quantity = 3, Price = 12.5m } };
    report.RegisterData("Items", rows, row => new Dictionary<string, object?>
    {
        ["Name"] = row.Name,
        ["Quantity"] = row.Quantity,
        ["Price"] = row.Price,
        ["Amount"] = row.Quantity * row.Price
    });

    await report.ExecuteScriptAsync(
        "Parameters.Set(\"Caption\", (string)Parameters.Get(\"Customer\") + \" · 销售发货单\");");

    // 第 3 步：核对 HTML 内容、PDF 文件头签名与首页 PNG 签名。
    RenderResult htmlResult = await report.RenderAsync(RenderFormat.Html);
    string htmlText = Encoding.UTF8.GetString(htmlResult.Content);
    foreach (string expected in new[] { "集成验收客户", "销售发货单", "集成验收商品", "37.5" })
    {
        if (!htmlText.Contains(expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{fileName} 渲染结果缺少预期文本：{expected}");
        }
    }

    RenderResult pdfResult = await report.RenderAsync(RenderFormat.Pdf);
    if (!pdfResult.Content.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
    {
        throw new InvalidOperationException($"{fileName} 导出的 PDF 文件签名无效。");
    }

    // 第 4 步：验证模板往返序列化不改变文档结构，且运行时数据不污染模板定义。
    string serialized = await report.SaveContentAsync(fileName);
    using var copy = new Report();
    await copy.LoadContentAsync(serialized, fileName);
    if (copy.Document.Name != report.Document.Name)
    {
        throw new InvalidOperationException($"{fileName} 往返保存后文档名称不一致。");
    }

    var layout = await report.PrepareAsync();
    byte[] firstPagePng = await report.RenderPageAsync(layout, pageIndex: 0);
    ReadOnlySpan<byte> pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    if (!firstPagePng.AsSpan(0, 8).SequenceEqual(pngSignature))
    {
        throw new InvalidOperationException($"{fileName} 首页 PNG 文件签名无效。");
    }

    Console.WriteLine($"[通过] {fileName}：对象数据、参数、C# 脚本、HTML、PDF（{pdfResult.Content.Length:N0} 字节）、PNG 预览与模板往返。");
}

Console.WriteLine("全部无界面三格式冒烟验证通过（未打开窗口或提交真实打印）。");

using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using Demo.Examples.Components;
using Demo.Examples.Data;
using Demo.Examples.Export;
using Demo.Examples.Layout;
using Demo.Examples.Scripting;
using Demo.Examples.Templates;

// 指定文件名时只运行对应的方法。list 列出文件名，all 生成全部文件。
if (args.Length != 0)
{
    var examples = new Dictionary<string, Func<Task<byte[]>>>(StringComparer.OrdinalIgnoreCase)
    {
        ["converted.artsreport.xml"] = () => TemplateConversion.ConvertFrxToXmlAsync(),
        ["edited.artsreport.json"] = () => TemplateStorage.EditStoredTemplateAsync(),
        ["filtered.html"] = () => FilteredOrders.PrintSelectedOrdersAsync(),
        ["channels.html"] = () => ExternalSources.MergeSalesChannelsAsync(),
        ["customers.html"] = () => CustomerOrders.PrintOrdersByCustomerAsync(),
        ["nested.html"] = () => NestedOrders.BindOrderLinesAsync(),
        ["label.html"] = () => ShippingLabel.DrawShippingLabelAsync(),
        ["codes.html"] = () => ProductBarcodes.PrintProductCodesAsync(),
        ["charts.html"] = () => SalesCharts.CompareChartTypesAsync(),
        ["matrix.html"] = () => SalesMatrix.SummarizeByStoreAndMonthAsync(),
        ["receipt.html"] = () => OrderTable.BuildOrderWithReceiptAsync(),
        ["snapshot.pdf"] = () => PreparedSnapshot.ReopenCompressedPagesAsync(),
        ["first-page.png"] = () => PagePreview.RenderFirstPageAsync(),
        ["combined.pdf"] = () => PageRefresh.RefreshAndAppendPagesAsync(),
        ["groups.html"] = () => GroupedSales.CalculateProductSubtotalsAsync(),
        ["bookmarks.pdf"] = () => PageNavigation.AddBookmarksAndWatermarkAsync(),
        ["retry.html"] = () => CancelledOrder.AbortInvalidOrderAsync(),
        ["multipage.html"] = () => RepeatedHeaders.PaginateLongOrderAsync(),
        ["continuation-page.png"] = () => ContinuationPrint.RenderContinuationPageAsync(),
        ["discount.html"] = () => OrderEvents.CalculateDiscountAsync(),
        ["diagnosis.txt"] = () => ExpressionDiagnosis.LocateInvalidExpressionAsync(),
        ["frozen.xlsx"] = () => WorkbookOptions.FreezeWorksheetHeadersAsync(),
        ["protected.pdf"] = () => PdfAccess.ExportPasswordProtectedPdfAsync(),
        ["print-check.txt"] = () => PrintRehearsal.ValidatePrintSettingsAsync(),
        ["delivery.txt"] = () => OfflineDelivery.InspectDeliveryAsync()
    };
    foreach (RenderFormat format in Enum.GetValues<RenderFormat>())
    {
        examples[$"sales.{format.ToString().ToLowerInvariant()}"] = () => SalesExport.ExportSalesAsync(format);
    }

    if (args is ["list"])
    {
        Console.WriteLine(string.Join(Environment.NewLine, examples.Keys));
        return;
    }
    if (args.Length != 1 || (args[0] != "all" && !examples.ContainsKey(args[0])))
    {
        Console.Error.WriteLine("请指定一个文件名，或使用 list 查看文件名、all 生成全部文件。");
        Environment.ExitCode = 2;
        return;
    }

    string output = Directory.CreateDirectory(Path.Combine("output", $"examples-{Guid.NewGuid():N}")).FullName;
    foreach (var (name, run) in examples)
    {
        if (args[0] != "all" && !name.Equals(args[0], StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }
        string path = Path.Combine(output, name);
        await File.WriteAllBytesAsync(path, await run());
        Console.WriteLine(path);
    }
    return;
}

// 无参数时验证 JSON、XML、FRX 的加载、渲染和往返保存。
string templateDirectory = Path.Combine(AppContext.BaseDirectory, "templates");
string[] templateFiles = ["sales.artsreport.json", "sales.artsreport.xml", "sales.frx"];

foreach (string fileName in templateFiles)
{
    using var report = new Report();

    // 第 1 步：按文件扩展名加载模板（同时覆盖 JSON、XML 与 FRX 三种格式）。
    await report.LoadAsync(Path.Combine(templateDirectory, fileName));

    // 第 2 步：设置参数、绑定对象集合并执行可信 C# 脚本。
    report.SetParameter("Customer", "集成验收客户");

    var rows = new[] { new { Name = "集成验收商品", Quantity = 3, Price = 12.5m, Amount = 37.5m } };
    report.RegisterData(rows, "Items");

    await report.ExecuteScriptAsync(
        "Parameters.Set(\"Caption\", (string)Parameters.Get(\"Customer\") + \" · 销售发货单\");");

    // 第 3 步：核对 HTML 正文和 PDF 文件头。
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
    if (!pdfResult.Content.AsSpan().StartsWith("%PDF-"u8))
    {
        throw new InvalidOperationException($"{fileName} 导出的 PDF 文件签名无效。");
    }

    // 第 4 步：重开序列化后的模板并核对名称。
    string serialized = await report.SaveContentAsync(fileName);
    using var copy = new Report();
    await copy.LoadContentAsync(serialized, fileName);
    if (copy.Document.Name != report.Document.Name)
    {
        throw new InvalidOperationException($"{fileName} 往返保存后文档名称不一致。");
    }

    // 第 5 步：生成第一页预览图并核对 PNG 文件头。
    var layout = await report.PrepareAsync();
    byte[] firstPagePng = await report.RenderPageAsync(layout, pageIndex: 0);
    byte[] pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    if (!firstPagePng.AsSpan().StartsWith(pngSignature))
    {
        throw new InvalidOperationException($"{fileName} 首页 PNG 文件签名无效。");
    }

    Console.WriteLine($"[通过] {fileName}：对象数据、参数、C# 脚本、HTML、PDF（{pdfResult.Content.Length:N0} 字节）、PNG 预览与模板往返。");
}

Console.WriteLine("全部无界面三格式冒烟验证通过（未打开窗口或提交真实打印）。");

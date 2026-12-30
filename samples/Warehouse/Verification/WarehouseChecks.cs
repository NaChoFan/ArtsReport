using System.Globalization;
using System.IO;
using System.IO.Compression;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using Demo.Warehouse.Models;
using Demo.Warehouse.Printing;
using Demo.Warehouse.Reporting;
using Demo.Warehouse.Services;
using Microsoft.Data.Sqlite;
using Report = ArtsReport.Wpf.Report;

namespace Demo.Warehouse.Verification;

/// <summary>在单独的工作目录运行仓储示例验收，使用真实报表包与本地 SQLite，全程不访问打印设备。</summary>
internal static class WarehouseChecks
{
    /// <summary>验证单据过账、两种取数方式、模板持久化和打印演练，并保留可人工检查的导出文件。</summary>
    /// <param name="directory">本次检查专用的空目录，禁止传入正在使用的业务工作目录。</param>
    /// <returns>全部断言通过并写入 summary.txt 后完成的任务。</returns>
    /// <exception cref="InvalidDataException">目录非空或业务结果与预期不一致。</exception>
    public static async Task RunAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        Require(!Directory.Exists(directory) || !Directory.EnumerateFileSystemEntries(directory).Any(),
            "验证必须在新的空目录中运行，避免覆盖现有单据或模板。");
        var session = new WarehouseSession(directory);
        var documents = session.Store.ListDocuments();
        var receipt = documents.First(item => item.IsInbound);
        var issue = documents.First(item => !item.IsInbound);
        var longest = documents.MaxBy(item => item.Lines.Count)!;
        var results = new List<string>
        {
            await CheckDocumentAsync(session, receipt, "receipt", false),
            await CheckDocumentAsync(session, issue, "issue", false),
            await CheckDocumentAsync(session, longest, "multipage", true)
        };
        // 只调用真实路径的纯校验步骤，不向打印系统发起非演练调用。
        ExpectRejected(() => WarehousePrinter.ValidateSilentPrinter(null), "需要指定打印机");
        ExpectRejected(() => WarehousePrinter.ValidateSilentPrinter("Microsoft Print to PDF"), "虚拟队列");
        results.Add("静默目标校验通过，拒绝未指定设备和虚拟 PDF 队列，未访问打印服务。");
        await CheckTemplateAsync(session, receipt);
        results.Add("同号模拟单据与只读 SQL 分别提供设计预览，单头、明细、参数和保存隔离通过。模板重开和重置通过。");
        await CheckPostingAsync(session);
        results.Add("切换空库、重启恢复、采购入库、销售出库、第二行超库整单回滚通过。");
        await File.WriteAllLinesAsync(Path.Combine(directory, "summary.txt"), results);
    }

    /// <summary>分别从业务快照与只读 SQL 生成同一单号，核对每页内容一致，并用短单和长单演练打印。</summary>
    /// <param name="session">检查专用的工作目录与数据库。</param>
    /// <param name="document">预期的完整业务单据。</param>
    /// <param name="prefix">本次输出的固定文件名前缀。</param>
    /// <param name="multiplePages">是否必须跨页。</param>
    /// <returns>核对、导出和演练均通过后的验收记录。</returns>
    private static async Task<string> CheckDocumentAsync(WarehouseSession session, StockDocument document,
        string prefix, bool multiplePages)
    {
        using var injected = await session.Reports.CreateInjectedAsync(document);
        using var byNumber = await session.Reports.CreateByNumberAsync(document.Number);
        Require(injected.CreateDbConnection is null && !injected.EnableDatabaseConnections,
            "注入模式不得建立数据库连接。");
        var factory = byNumber.CreateDbConnection ?? throw new InvalidDataException("按单号查询缺少连接工厂。");
        foreach (var source in byNumber.Document.DataSources)
        {
            var metadata = byNumber.Document.DataConnections.Single(item => item.Name == source.ConnectionName);
            using var connection = factory(source, metadata);
            var settings = new SqliteConnectionStringBuilder(connection.ConnectionString);
            Require(settings.Mode == SqliteOpenMode.ReadOnly && settings.DataSource == session.DatabasePath,
                $"{source.Name} 未指向指定的只读仓库。");
        }

        var snapshot = await injected.PrepareAsync();
        var queried = await byNumber.PrepareAsync();
        CheckLayout(snapshot, document, multiplePages);
        CheckLayout(queried, document, multiplePages);
        Require(snapshot.Pages.Count == queried.Pages.Count &&
            VisibleText(snapshot).SequenceEqual(VisibleText(queried)), $"{document.Number} 的两种取数方式分页或内容不一致。");
        await ExportAsync(injected, snapshot, Path.Combine(session.DirectoryPath, prefix + "-injected"));
        await ExportAsync(byNumber, queried, Path.Combine(session.DirectoryPath, prefix + "-sql"));

        bool silent = multiplePages;
        string rehearsal = await new WarehousePrinter().PrintAsync(silent ? byNumber : injected,
            document.Number, null, 2, silent, rehearsal: true);
        Require(rehearsal.Contains(silent ? "静默打印演练" : "普通打印演练") &&
            rehearsal.Contains($"{queried.Pages.Count} 页 × 2 份") && rehearsal.Contains("未提交打印队列"),
            $"打印演练结果异常，{rehearsal}");
        return $"{prefix} · {document.Title} {document.Number} · {document.Lines.Count} 行 · " +
            $"{document.TotalQuantity} 件 · {document.TotalAmount:F2} 元 · {queried.Pages.Count} 页 · " +
            $"注入与只读参数查询一致{Environment.NewLine}{rehearsal}";
    }

    /// <summary>按物理页和组件记录文本，忽略装饰线条，保留页号以识别换页位置不一致。</summary>
    /// <param name="layout">报表准备后的分页快照。</param>
    /// <returns>按页面和布局顺序排列的可见文字。</returns>
    private static IEnumerable<(int Page, string Name, string Text)> VisibleText(ReportLayoutDocument layout) =>
        from page in layout.Pages
        from band in page.Bands
        from component in band.Components
        where component.IsVisible && component.Content is TextLayoutContent
        select (page.PageNumber, component.SourceName, ((TextLayoutContent)component.Content!).Text);

    /// <summary>逐行校验 SKU、商品名称和成交金额。单号必须出现在每一页，合计只能出现一次。</summary>
    /// <param name="layout">本次生成的真实分页结果。</param>
    /// <param name="document">用于核对的业务单据。</param>
    /// <param name="multiplePages">长单为真，短单必须恰好一页。</param>
    private static void CheckLayout(ReportLayoutDocument layout, StockDocument document, bool multiplePages)
    {
        int count = layout.Pages.Count;
        var fields = VisibleText(layout).ToLookup(item => item.Name, item => item.Text);
        string number = document.Number;
        Require(multiplePages ? count > 1 : count == 1, $"{number} 页数异常，实际 {count} 页。");
        Require(fields["DocumentNo"].SequenceEqual(Enumerable.Repeat(number, count)) &&
            fields["DocumentTitle"].SequenceEqual(Enumerable.Repeat(document.Title, count)) &&
            fields["Party"].SequenceEqual([document.Partner]), $"{number} 单号、抬头或往来单位不一致。");
        Require(fields["ItemSku"].SequenceEqual(document.Lines.Select(line => line.Sku)) &&
            fields["ItemName"].SequenceEqual(document.Lines.Select(line => line.Name)) &&
            fields["ItemAmount"].SequenceEqual(document.Lines.Select(line => line.Amount.ToString("F2", CultureInfo.InvariantCulture))),
            $"{number} 商品行缺失、串单或成交金额不一致。");
        Require(fields["QuantityTotal"].SequenceEqual([document.TotalQuantity.ToString(CultureInfo.InvariantCulture)]) &&
            fields["AmountTotal"].SequenceEqual([document.TotalAmount.ToString("F2", CultureInfo.InvariantCulture)]),
            $"{number} 合计数量或金额错误。");
    }

    /// <summary>复用刚验收的布局，导出 PDF、Excel 工作簿以及各页预览图，检查文件头与工作簿结构。</summary>
    /// <param name="report">已完成准备、尚未释放的报表。</param>
    /// <param name="layout">与该实例对应的分页快照。</param>
    /// <param name="path">当前验证目录内不含扩展名的文件路径。</param>
    /// <returns>所有文件写入并通过基本格式检查后完成的任务。</returns>
    private static async Task ExportAsync(Report report, ReportLayoutDocument layout, string path)
    {
        byte[] pdf = (await report.RenderPreparedAsync(RenderFormat.Pdf)).Content;
        Require(pdf.AsSpan().StartsWith("%PDF-"u8), "PDF 导出格式异常。");
        await File.WriteAllBytesAsync(path + ".pdf", pdf);
        byte[] excel = (await report.RenderPreparedAsync(RenderFormat.Xlsx)).Content;
        using (var workbook = new ZipArchive(new MemoryStream(excel, writable: false), ZipArchiveMode.Read))
        {
            Require(workbook.GetEntry("xl/workbook.xml") is { Length: > 0 } &&
                workbook.GetEntry("xl/worksheets/sheet1.xml") is { Length: > 0 }, "Excel 工作簿缺少工作表。");
        }
        await File.WriteAllBytesAsync(path + ".xlsx", excel);
        for (int index = 0; index < layout.Pages.Count; index++)
        {
            byte[] png = await report.RenderPageAsync(layout, index);
            Require(png.Length > 8 && png.AsSpan(1, 3).SequenceEqual("PNG"u8), "预览页面格式异常。");
            await File.WriteAllBytesAsync($"{path}-{index + 1}.png", png);
        }
    }

    /// <summary>经设计器使用的临时数据协议回读预览，核对单头、明细来源及查询次数。</summary>
    /// <param name="report">按当前模式创建的报表。只读连接的调用会记录源名。</param>
    /// <param name="expected">预期显示的模拟单据或库内已过账单据。</param>
    /// <param name="useSql">为真时必须分别通过授权工厂执行两张表的查询，否则不能建立连接。</param>
    /// <returns>预览协议校验完成并将数据交给报表后结束。</returns>
    private static async Task CheckDesignerPreviewAsync(Report report, StockDocument expected, bool useSql)
    {
        var calls = new List<string>();
        var factory = report.CreateDbConnection;
        report.CreateDbConnection = (source, connection) =>
        {
            calls.Add(source.Name);
            return factory?.Invoke(source, connection) ?? throw new InvalidDataException("注入设计不应访问数据库。");
        };
        string content = await WarehouseSnapshot.PreviewAsync(report, useSql ? null : expected);
        await report.SetDesignerPreviewDataAsync(content);
        var data = await ReportPreviewData.Parse(report.Document, content).ResolveAsync(report.Document);
        Require(useSql ? calls.Order().SequenceEqual(["Header", "Lines"]) : calls.Count == 0,
            "设计预览没有按当前取数模式执行模板查询。");
        var header = data.Tables.Single(table => table.Name == "Header").Rows.Single();
        var lines = data.Tables.Single(table => table.Name == "Lines").Rows;
        Require(Equals(data.Parameters.Get("Number"), expected.Number) &&
            Equals(header.Get("Number"), expected.Number) && Equals(header.Get("Partner"), expected.Partner) &&
            lines.All(row => Equals(row.Get("Number"), expected.Number)) &&
            lines.Select(row => row.Get("Sku")).SequenceEqual(expected.Lines.Select(line => line.Sku)),
            "设计预览的单号、单头或商品明细来自错误的数据源。");
    }

    /// <summary>在验证副本上通过报表 API 改动抬头，模拟设计保存后的重启、按单号输出及恢复内置模板。</summary>
    /// <param name="session">当前一次性目录中的会话。</param>
    /// <param name="receipt">用于确认新版抬头的采购单。</param>
    /// <returns>保存、重开与还原验证通过后完成的任务。</returns>
    private static async Task CheckTemplateAsync(WarehouseSession session, StockDocument receipt)
    {
        const string company = "演示采购中心";
        string path = session.Reports.TemplatePath(true);
        string issuePath = session.Reports.TemplatePath(false);
        string original = await File.ReadAllTextAsync(path);
        string issue = await File.ReadAllTextAsync(issuePath);
        // 同一个单号故意准备两份不同数据，防止查询模式误用界面中的旧单头和明细。
        var sample = receipt with
        {
            Partner = "PreviewPartner",
            Lines = [receipt.Lines[0] with { Sku = "PreviewSku" }]
        };
        foreach (bool useSql in new[] { false, true })
        {
            using var report = useSql
                ? await session.Reports.CreateByNumberAsync(sample.Number)
                : await session.Reports.CreateInjectedAsync(sample);
            await CheckDesignerPreviewAsync(report, useSql ? receipt : sample, useSql);
            report.Document.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
                .OfType<TextObject>().Single(item => item.Name == "Company").Text = company;
            await report.SaveAsync(path);
            string template = await File.ReadAllTextAsync(path);
            Require(!template.Contains(receipt.Number) && !template.Contains(receipt.Lines[0].Sku)
                && !template.Contains(sample.Partner) && !template.Contains(sample.Lines[0].Sku)
                && !template.Contains(Path.GetFileName(session.DatabasePath)), "模板保存了临时预览数据或数据库路径。");
        }
        var reopened = new WarehouseSession(session.DirectoryPath);
        using var saved = await reopened.Reports.CreateByNumberAsync(receipt.Number);
        using var snapshot = await reopened.Reports.CreateInjectedAsync(receipt);
        var sqlText = VisibleText(await saved.PrepareAsync()).ToArray();
        Require(sqlText.Any(item => item.Name == "Company" && item.Text == company)
            && sqlText.SequenceEqual(VisibleText(await snapshot.PrepareAsync())),
            "重新打开后未使用保存的入库模板。");
        reopened.Reports.ResetTemplate(true);
        Require(await File.ReadAllTextAsync(path) == original && await File.ReadAllTextAsync(issuePath) == issue,
            "重置入库模板失败或影响了出库模板。");
    }

    /// <summary>在独立空库验证过账、按单号查询与超库回滚，确保业务库和报表使用相同的连接设置。</summary>
    /// <param name="session">可切换至验证专用空库的工作会话。</param>
    /// <returns>过账结果持久化且原始连接恢复后完成的任务。</returns>
    private static async Task CheckPostingAsync(WarehouseSession session)
    {
        session.Connect(Path.Combine(session.DirectoryPath, "empty.db"), seedDocuments: false);
        var reopened = new WarehouseSession(session.DirectoryPath);
        var store = reopened.Store;
        Require(reopened.DatabasePath == session.DatabasePath && store.ListDocuments().Count == 0,
            "重启后未恢复新建的空仓库。");
        var products = store.ListProducts();
        string first = products[0].Sku;
        string second = products[1].Sku;
        var receipt = store.Post(true, "测试供应商", "收货员", [new(first, 10, 1.23m), new(second, 2, 3.25m)]);
        Require(receipt.TotalAmount == 18.80m && store.ListProducts()[0].Stock == 10, "新建入库单金额或库存错误。");
        var issue = store.Post(false, "测试客户", "发货员", [new(first, 3, 2.15m)]);
        var before = store.ListProducts();
        Require(issue.TotalAmount == 6.45m && before[0].Stock == 7 && before[1].Stock == 2,
            "出库单过账未按实际成交价和数量扣减。");
        using var report = await reopened.Reports.CreateByNumberAsync(issue.Number);
        CheckLayout(await report.PrepareAsync(), issue, false);
        string path = Path.Combine(session.DirectoryPath, "posted-by-number.pdf");
        await reopened.ExportPdfAsync(issue.Number, path);
        Require(new FileInfo(path).Length > 0, "重启后未能仅凭单号导出出库单。");
        ExpectRejected(() => store.Post(false, "测试客户", "发货员", [new(first, 1, 1m), new(second, 3, 1m)]),
            "库存不足");
        Require(before.SequenceEqual(store.ListProducts()) && store.ListDocuments().Count == 2,
            "第二行超库后仍留下前一行扣减或未完成的单据。");
        session.Connect(session.DefaultDatabase);
    }

    /// <summary>检查预期拒绝路径，防止把无关错误当成业务校验通过。</summary>
    /// <param name="action">预期被拒绝的操作。</param>
    /// <param name="reason">预期异常消息中必须包含的原因。</param>
    private static void ExpectRejected(Action action, string reason)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException error) when (error.Message.Contains(reason))
        {
            return;
        }
        throw new InvalidDataException($"未按预期拒绝操作，期望原因是“{reason}”。");
    }

    /// <summary>检查验收条件，首个错误交由启动入口记录并以非零状态结束。</summary>
    /// <param name="condition">实际结果是否满足预期。</param>
    /// <param name="message">失败时用于定位问题的描述。</param>
    /// <exception cref="InvalidDataException">验收条件不满足。</exception>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}

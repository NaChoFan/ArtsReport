using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using ProductReport = ArtsReport.WinForms.Report;

namespace ArtsReport.WinForms.ProductTests.Preview;

/// <summary>真实准备两组页面，验证桌面共用的导出和打印策略；打印由本地测试替身截获。</summary>
internal sealed class PreviewOutputChecks : IPrintService
{
    private int _jobs;
    private string? _target;

    /// <summary>验证业务窗口不会在断打时输出整单，换批次后不会输出过期记录。</summary>
    internal static async Task RunAsync(Action<bool, string> check)
    {
        const string template = """
            <Report>
              <ReportPage Name="A" PaperWidth="80" PaperHeight="70">
                <DataBand Name="Printed" Height="24" RowCount="1">
                  <TextObject Name="Old" Width="120" Height="22" Text="RowOld"/>
                </DataBand>
                <DataBand Name="Remaining" Height="24" RowCount="1">
                  <TextObject Name="New" Width="120" Height="22" Text="RowNew"/>
                </DataBand>
              </ReportPage>
            </Report>
            """;
        PreviewOutputChecks printer = new();
        using ProductReport report = new(printer);
        using ProductReport disabled = new();
        check(report.HasPreviewPrinter && !disabled.HasPreviewPrinter, "打印授权未随宿主设置。");
        await disabled.LoadFromStringAsync(template, "preview.frx");
        disabled.DefaultPrinterName = "准备时的队列";
        var waiting = await disabled.PrepareAsync();
        disabled.DefaultPrinterName = "修改后的队列";
        // 模拟用户关闭选机窗口，不查询系统设备。没有明确目标时不得改投默认设备。
        var cancelled = await disabled.ConfirmPreviewPrintAsync(waiting, _ => throw new Exception("默认打印错误地走了宿主确认。"),
            (range, preferred, _) =>
            {
                check(range.Contains("整单", StringComparison.Ordinal) && preferred == "准备时的队列", "选机未使用预览批次的设置。");
                return Task.FromResult<PrintOptions?>(null);
            }, default);
        check(cancelled is null, "用户取消选机不应提交。");
        await report.LoadFromStringAsync(template, "preview.frx");
        report.DefaultPrinterName = "断打测试队列";
        var full = await report.PrepareAsync();
        var first = ContinuationDraft.FindFirstRow(full);
        check(first is not null, "已有明细行的预览未开放断打。");
        var draft = new ContinuationDraft(null, first) { PrintedRows = "1", PositionMode = 1, StartTop = "25" };
        var next = await report.PrepareContinuationAsync(draft.Read());
        var settings = new PreviewExportOptions
        {
            Format = RenderFormat.Xlsx, FrozenRows = "2", FrozenColumns = "1", SheetOverrides = "1，,0",
            FitToPage = true, CellPaddingOverlay = true, RichTextAsDrawing = true,
        };
        var xlsx = (XlsxExportOptions)settings.CreateOptions()!;
        check(xlsx is { FrozenRowCount: 2, FrozenColumnCount: 1, FitToPage: true, RichTextAsDrawing: true,
            AllowFormulas: false, CellPaddingMode: XlsxCellPaddingMode.DrawingOverlay }
            && xlsx.WorksheetFreezePanes![1] is { FrozenRowCount: null, FrozenColumnCount: 0 }, "XLSX 设置没有完整传递。");
        settings.Format = RenderFormat.Ods;
        var ods = (OdsExportOptions)settings.CreateOptions()!;
        check(ods.FrozenRowCount == 2 && ods.WorksheetFreezePanes![1].FrozenRowCount == 0, "ODS 空值未按本格式处理。");
        settings.SheetOverrides = "1,2,3\r\n1,0,0";
        try { settings.CreateOptions(); throw new InvalidOperationException("接受了重复表号。"); }
        catch (FormatException) { check(true, "拒绝重复表号"); }
        string directory = Directory.CreateTempSubdirectory("ArtsReport-Preview-").FullName;
        try
        {
            settings.Format = RenderFormat.Txt;
            string file = Path.Combine(directory, "sales.txt");
            await settings.ExportAsync(report, next, file, default);
            string text = await File.ReadAllTextAsync(file);
            check(text.Contains("RowNew") && !text.Contains("RowOld"), "断打文件混入旧记录。");
            report.DefaultPrinterName = "不应改投";
            Func<string, string?, CancellationToken, Task<PrintOptions?>> forbidden =
                (_, _, _) => throw new Exception("宿主打印不得进入选机入口。");
            check(await report.ConfirmPreviewPrintAsync(next, _ => Task.FromResult(false), forbidden, default) is null &&
                printer._jobs == 0, "取消宿主确认后不可发送作业。");
            var receipt = await report.ConfirmPreviewPrintAsync(next, message =>
            {
                check(message.Contains("断打", StringComparison.Ordinal) && message.Contains("断打测试队列", StringComparison.Ordinal),
                    "用户未收到断打范围和准备时的队列提示。");
                return Task.FromResult(true);
            }, forbidden, default);
            check(receipt is { Success: true, Message: "测试已截获断打内容。" } && printer._jobs == 1 &&
                printer._target == "断打测试队列", "断打打印未按准备时目标提交一次或回执丢失。");
            check(ReferenceEquals(full, report.PreparedPages), "输出改变了整单。");
            settings.SheetOverrides = "";
            settings.FrozenColumns = settings.FrozenRows = "";
            foreach (var format in PreviewExportOptions.Formats)
            {
                settings.Format = format;
                string output = Path.Combine(directory, "full." + settings.Extension);
                await settings.ExportAsync(report, full, output, default);
                check(new FileInfo(output).Length > 0, $"{format} 没有生成完整文件。");
            }
            try
            {
                await report.ConfirmPreviewPrintAsync(next, async _ => { await report.PrepareAsync(); return true; }, forbidden, default);
                throw new Exception("确认期间更新的报表仍提交了旧断打。");
            }
            catch (InvalidOperationException) { check(printer._jobs == 1, "确认期间换稿后不应提交打印。"); }
            foreach (var old in new[] { full, next })
            {
                try { await report.PrintPreviewAsync(old, default); throw new Exception("过期布局进入打印队列。"); }
                catch (InvalidOperationException) { check(printer._jobs == 1, "提交了过期作业。"); }
                try { await settings.ExportAsync(report, old, file, default); throw new Exception("过期布局覆盖了已有文件。"); }
                catch (InvalidOperationException) { check(await File.ReadAllTextAsync(file) == text, "拒绝过期布局时改变了文件。"); }
            }
        }
        finally
        {
            foreach (string path in Directory.EnumerateFiles(directory)) File.Delete(path);
            Directory.Delete(directory);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("预览不应枚举打印机。");

    /// <summary>只接收断打布局，核对剩余数据且不能携带临时文件。</summary>
    /// <param name="job">业务窗口提交的当前预览作业。</param>
    /// <param name="cancellationToken">已取消的作业不能改变提交计数。</param>
    /// <returns>本地接收结果，未访问系统设备。</returns>
    public Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (job.ContentKind != PrintJobContentKind.Layout || job.Layout is null || !string.IsNullOrEmpty(job.FilePath))
            throw new InvalidDataException("断打应直接接收准备好的布局。");
        var rows = job.Layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => component.Content).OfType<TextLayoutContent>().Select(content => content.Text).ToArray();
        _target = job.Options.PrinterName;
        _jobs++;
        return Task.FromResult(new PrintResult(rows.Contains("RowNew") && !rows.Contains("RowOld"), "测试已截获断打内容。"));
    }
}

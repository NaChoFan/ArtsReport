using ArtsReport.Desktop.Shared.Preview;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using ProductReport = ArtsReport.WinForms.Report;

namespace ArtsReport.WinForms.ProductTests.Preview;

/// <summary>真实准备两组页面，验证桌面共用的导出和打印策略；打印由本地测试替身截获。</summary>
internal sealed class PreviewOutputChecks : IPrintService
{
    private int _jobs;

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
        await report.LoadFromStringAsync(template, "preview.frx");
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
            check((await report.PrintPreviewAsync(next, default)).Success && printer._jobs == 1, "断打打印未通过注入服务提交一次。");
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
            await report.PrepareAsync();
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

    /// <inheritdoc />
    public async Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        byte[] pdf = await File.ReadAllBytesAsync(job.FilePath, cancellationToken);
        _jobs++;
        return new(pdf.AsSpan().StartsWith("%PDF-"u8), "测试已截获打印内容。");
    }
}

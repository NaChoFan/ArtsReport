using System.IO;
using ArtsReport.Rendering;
using Demo.Warehouse.Models;

namespace Demo.Warehouse.ViewModels;

/// <summary>工作台的业务操作；只在显式过账时改变库存，所有报表输出均可重复执行。</summary>
internal sealed partial class WorkspaceViewModel
{
    /// <summary>串行运行用户发起的操作，异常时保留选单并显示原始失败原因。</summary>
    /// <param name="action">由 XAML 命令传入的操作标识。</param>
    /// <returns>在对话框关闭或异步输出结束后完成。</returns>
    private async Task ExecuteAsync(string? action)
    {
        if (_busy || action == null) return;
        _busy = true;
        OnPropertyChanged(nameof(Interactive));
        try
        {
            switch (action)
            {
                case "Receive":
                case "Issue":
                    var entry = new EntryViewModel(_session.Store, action == "Receive");
                    _dialogs.Edit(entry);
                    if (entry.Posted is { } posted)
                    {
                        Reload(posted.Number, true);
                        Status = $"{posted.Title} {posted.Number} 已过账，库存已更新。";
                    }
                    return;
                case "Connection":
                    var settings = new ConnectionViewModel(_session, _dialogs);
                    _dialogs.Configure(settings);
                    if (settings.Saved)
                    {
                        OnPropertyChanged(nameof(DatabasePath));
                        Reload(clear: true);
                        SourceIndex = 1;
                        PrinterName = null;
                        Status = $"已连接 {Path.GetFileName(DatabasePath)}，报表按单号读取。";
                    }
                    return;
                case "Reload":
                    Reload(Selected?.Number);
                    Status = "已从当前仓库重新加载单据。";
                    return;
                case "Printers":
                    await LoadPrintersAsync();
                    return;
            }
            if (Selected is { } document) await ReportActionAsync(document, action);
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            _dialogs.ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            OnPropertyChanged(nameof(Interactive));
        }
    }

    /// <summary>设计和重置直接操作可写模板，其他输出均重新载入已保存版式并按当前模式取数。</summary>
    /// <param name="document">本次操作开始前锁定的完整单据。</param>
    /// <param name="action">设计、恢复、预览、导出或打印。</param>
    /// <returns>报表处理的异步任务。</returns>
    private async Task ReportActionAsync(StockDocument document, string action)
    {
        var reports = _session.Reports;
        bool useSql = SourceIndex == 1;
        if (action == "Design")
        {
            Status = "正在打开设计器，请在设计器中保存修改。";
            await reports.DesignAsync(document, useSql);
            Status = $"设计器已关闭。当前模板为 {reports.TemplatePath(document.IsInbound)}";
            return;
        }
        if (action == "Reset")
        {
            if (!_dialogs.ConfirmReset(document.Title)) return;
            string path = reports.TemplatePath(document.IsInbound);
            string backup = path + "." + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".bak";
            if (File.Exists(path)) File.Copy(path, backup);
            reports.ResetTemplate(document.IsInbound);
            Status = $"已恢复{document.Title}模板，备份位置 {backup}";
            return;
        }

        Status = $"正在准备 {document.Number}…";
        using var report = useSql
            ? await reports.CreateByNumberAsync(document.Number)
            : await reports.CreateInjectedAsync(document);
        switch (action)
        {
            case "Preview":
                await report.ShowAsync();
                Status = $"已关闭 {document.Number} 的预览。";
                break;
            case "Pdf":
            case "Excel":
                bool pdf = action == "Pdf";
                string? output = _dialogs.ExportFile(document.Number, pdf ? "pdf" : "xlsx");
                if (output == null) { Status = "已取消导出。"; return; }
                var result = await report.RenderAsync(pdf ? RenderFormat.Pdf : RenderFormat.Xlsx);
                await File.WriteAllBytesAsync(output, result.Content);
                Status = $"已导出 {output}";
                break;
            case "Print":
            case "Silent":
            case "Rehearse":
                if (!int.TryParse(Copies, out int copies) || copies is < 1 or > 99)
                    throw new ArgumentException("打印份数应为 1 到 99 之间的整数。");
                // 只有单独的演练按钮允许跳过队列，打印按钮与 Ctrl+P 始终打开系统对话框。
                Status = await _printer.PrintAsync(report, document.Number, PrinterName, copies,
                    silent: action == "Silent", rehearsal: action == "Rehearse");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }
}

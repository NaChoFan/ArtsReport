using System.Printing;
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using ArtsReport.Printing.Core;
using PrintException = ArtsReport.Printing.Core.PrintException;

namespace FastReport.Printing;

/// <summary>单次 WPF 队列提交，使用驱动的打印票据，不更改系统默认值。</summary>
internal static class WindowsPrintQueue
{
    /// <summary>解析指定或默认队列，按需提示用户并将固定页面交给选定的队列。</summary>
    /// <param name="options">本次打印机名及份数。</param>
    /// <param name="showDialog">是否允许用户在对话框中改选设备、份数或取消。</param>
    /// <param name="pages">按需绘制的准备页。</param>
    /// <param name="name">队列显示的作业名。</param>
    /// <returns>写入完成的回执；用户取消返回空。驱动拒绝和写入失败直接向上抛出。</returns>
    internal static PrintResult? Submit(PrintOptions options, bool showDialog, PreparedPaginator pages, string name)
    {
        using var server = new LocalPrintServer();
        using var initial = string.IsNullOrWhiteSpace(options.PrinterName)
            ? server.DefaultPrintQueue
            : server.GetPrintQueue(options.PrinterName);
        if (initial is null) throw new PrintException("没有可用的打印机，请设置默认打印机或指定队列。");

        var ticket = (initial.UserPrintTicket ?? initial.DefaultPrintTicket ?? new PrintTicket()).Clone();
        ticket.CopyCount = options.Copies;
        if (!showDialog) return Write(initial, ticket, pages, name);

        var dialog = new PrintDialog { PrintQueue = initial, PrintTicket = ticket };
        if (dialog.ShowDialog() != true) return null;
        var selected = dialog.PrintQueue ?? throw new PrintException("未选中可用的打印队列。");
        // 系统可能重建或改选队列。只为新实例单独释放句柄，初始队列由外层管理。
        using var replacement = ReferenceEquals(selected, initial) ? null : selected;
        return Write(selected, dialog.PrintTicket, pages, name);
    }

    /// <summary>拒绝不可用队列和被驱动更改的份数。同步写入失败时不重试，以免重复出纸。</summary>
    /// <param name="queue">最终确认的设备。</param>
    /// <param name="ticket">仅对此作业有效的票据。</param>
    /// <param name="pages">已完成布局的页面。</param>
    /// <param name="name">当前作业名称。</param>
    /// <returns>系统写入完成回执，不能证明物理设备已经出纸。</returns>
    private static PrintResult Write(PrintQueue queue, PrintTicket ticket, PreparedPaginator pages, string name)
    {
        queue.Refresh();
        if (queue.IsOffline || queue.IsPaused || queue.IsInError || queue.IsNotAvailable)
            throw new PrintException($"打印队列“{queue.FullName}”当前不可用，状态为 {queue.QueueStatus}。");
        var validated = queue.MergeAndValidatePrintTicket(queue.DefaultPrintTicket, ticket).ValidatedPrintTicket;
        if ((validated.CopyCount ?? 1) != (ticket.CopyCount ?? 1))
            throw new PrintException($"打印机“{queue.FullName}”无法按指定份数提交作业。");

        // 系统对话框可能重入刷新或关窗，驱动票据确认后仍须核对原整单和断打来源。
        pages.VerifySubmission();
        queue.CurrentJobSettings.Description = name;
        var writer = PrintQueue.CreateXpsDocumentWriter(queue);
        // XPS 写入器也能通过事件报告取消和失败。用户已确认后的驱动取消不能冒充成功。
        Exception? failure = null;
        writer.WritingCancelled += (_, args) => failure = args.Error ?? new PrintException("打印队列取消了作业。");
        writer.WritingCompleted += (_, args) =>
        {
            failure ??= args.Error;
            if (args.Cancelled) failure ??= new PrintException("打印队列取消了作业。");
        };
        writer.Write(pages, validated);
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return new PrintResult(true, $"作业已提交到打印队列“{queue.FullName}”。");
    }
}

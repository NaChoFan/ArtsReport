using System.Printing;
using System.Windows.Controls;
using ArtsReport.Layout;
using ArtsReport.Printing.Platform;
using ArtsReport.Wpf;

namespace Demo.Warehouse.Printing;

/// <summary>入出库单的 Windows 打印入口。演练只制作纸面，普通打印允许改选队列，静默打印必须明确指定设备。</summary>
public sealed class WarehousePrinter
{
    /// <summary>只读枚举本机打印机及已连接的网络队列，默认队列排在前面，不检查设备是否在线。</summary>
    /// <returns>可用于选择的队列名。系统未安装打印机时返回空列表。</returns>
    public IReadOnlyList<string> ListPrinters()
    {
        var service = new PlatformPrintService();
        return service.GetPrintersAsync().GetAwaiter().GetResult()
            .OrderByDescending(printer => printer.IsDefault)
            .ThenBy(printer => printer.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(printer => printer.Name)
            .ToArray();
    }

    /// <summary>准备单据并按打印用途绘制全部页面，演练时提前返回，正常提交时只写入一次队列。</summary>
    /// <param name="report">本次单据已绑定业务行或单号的报表，生命周期由调用方管理。</param>
    /// <param name="documentNumber">显示在队列作业名和操作记录中的业务单号。</param>
    /// <param name="printerName">目标设备。普通打印留空时预选系统默认队列，真实静默打印不允许留空。</param>
    /// <param name="copies">初始打印份数，范围为 1 至 99；普通打印最终采用用户在对话框确认的份数。</param>
    /// <param name="silent">为真时绕过系统选项对话框，并拒绝已知需另存文件或输入收件人的虚拟设备。</param>
    /// <param name="rehearsal">为真时不查设备、不打开打印窗口、不提交队列，可用于无打印机的开发环境。</param>
    /// <returns>演练、用户取消或队列已提交的说明。队列提交并不表示已实际出纸。</returns>
    /// <exception cref="ArgumentOutOfRangeException">份数超出允许范围。</exception>
    /// <exception cref="InvalidOperationException">缺少目标设备、设备不可用或驱动拒绝所需打印设置。</exception>
    public async Task<string> PrintAsync(Report report, string documentNumber, string? printerName,
        int copies, bool silent, bool rehearsal)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentNumber);
        CheckCopies(copies);
        if (silent && !rehearsal) ValidateSilentPrinter(printerName);

        // 两种绑定方式在这里统一分页一次，之后的交互、打印都只读本次快照。
        var layout = await report.PrepareAsync();
        var pages = await Task.Run(() => WarehousePaginator.RenderAsync(layout));
        string mode = silent ? "静默打印" : "普通打印";
        if (rehearsal)
        {
            string target = string.IsNullOrWhiteSpace(printerName) ? "未选设备" : printerName;
            return $"{mode}演练 · {documentNumber} · {pages.PageCount} 页 × {copies} 份 · {target} · 未提交打印队列";
        }

        // Windows Shell 的 PDF 关联程序无法保证多份或无窗口打印。使用本次作业的票据，不改用户的默认设备或偏好。
        using var server = new LocalPrintServer();
        var dialog = silent ? null : new PrintDialog();
        using var initial = string.IsNullOrWhiteSpace(printerName)
            ? dialog?.PrintQueue
            : server.GetPrintQueue(printerName);
        var ticket = (initial?.UserPrintTicket ?? initial?.DefaultPrintTicket ?? new PrintTicket()).Clone();
        ticket.CopyCount = copies;
        // 在默认纸张为 Letter 的设备上也按仓储模板的 A4 规格发起打印。其他纸型保留驱动设置。
        if (Math.Abs(pages.PageSize.Width - LayoutUnitConverter.MillimetersToPixels(210)) < 1
            && Math.Abs(pages.PageSize.Height - LayoutUnitConverter.MillimetersToPixels(297)) < 1)
        {
            ticket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
            ticket.PageOrientation = PageOrientation.Portrait;
        }

        if (dialog is null)
        {
            if (initial is null) throw new InvalidOperationException("已选打印机不可用，请刷新设备列表。");
            CheckSilentDestination(initial.QueueDriver?.Name, initial.QueuePort?.Name);
            return Submit(initial, ticket, pages, documentNumber, mode);
        }

        // 即使系统未设默认打印机，也允许在系统对话框中选择可用设备。
        if (initial is not null) dialog.PrintQueue = initial;
        dialog.PrintTicket = ticket;
        if (dialog.ShowDialog() != true) return $"已取消打印 · {documentNumber} · 未提交打印队列";
        var selected = dialog.PrintQueue ?? throw new InvalidOperationException("未选择打印机。");
        using var replacement = ReferenceEquals(selected, initial) ? null : selected;
        return Submit(selected, dialog.PrintTicket, pages, documentNumber, mode);
    }

    /// <summary>检查初始份数和系统对话框确认的份数，防止误输入导致成批出纸。</summary>
    /// <param name="copies">本次作业的请求份数。</param>
    /// <exception cref="ArgumentOutOfRangeException">份数不在 1 至 99 之间。</exception>
    private static void CheckCopies(int copies)
    {
        if (copies is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(copies), "打印份数应为 1 至 99。");
    }

    /// <summary>在访问打印服务前检查静默目标，未指定设备时不能回退到系统默认队列。</summary>
    /// <param name="printerName">调用方明确选择的队列名称。</param>
    /// <exception cref="InvalidOperationException">设备名为空或属于需要人工交互的已知虚拟设备。</exception>
    internal static void ValidateSilentPrinter(string? printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
            throw new InvalidOperationException("静默打印需要指定打印机，请先选择设备。");
        CheckSilentDestination(printerName);
    }

    /// <summary>按名称识别常见的文件或传真队列，供工作台提示和提交前的驱动检查复用。</summary>
    /// <param name="identifier">队列名、驱动名或端口名，允许为空。</param>
    /// <returns>该目标可能在提交时要求交互输入时返回真。</returns>
    internal static bool RequiresInteraction(string? identifier)
    {
        string[] markers = ["PDF", "XPS", "OneNote", "Fax", "传真", "FILE:", "PORTPROMPT:", "NUL:", "Document Image Writer"];
        return identifier is not null && markers.Any(marker => identifier.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>识别需要用户进一步输入的常见设备、驱动及端口。静默模式不能替用户选择输出文件或传真号码。</summary>
    /// <param name="identifiers">队列名或驱动名、端口名，仅用于识别，绝不依据名称更换打印机。</param>
    /// <exception cref="InvalidOperationException">命中常见虚拟设备或文件端口。</exception>
    private static void CheckSilentDestination(params string?[] identifiers)
    {
        if (identifiers.Any(RequiresInteraction))
            throw new InvalidOperationException("该虚拟队列可能要求选择文件或输入收件人，请改用普通打印，或指定实体打印机。");
    }

    /// <summary>验证队列与本次票据，只写入一次。写入异常不自动重试，以免同一单据被重复打印。</summary>
    /// <param name="queue">静默指定或用户最终确认的队列。</param>
    /// <param name="ticket">只属于本作业的打印票据。</param>
    /// <param name="pages">已按打印条件渲染的固定物理页。</param>
    /// <param name="number">用于识别作业的单据编号。</param>
    /// <param name="mode">当前操作记录中显示的打印方式。</param>
    /// <returns>写入器报告成功、取消时的说明；失败时抛出具体错误。</returns>
    private static string Submit(PrintQueue queue, PrintTicket ticket, WarehousePaginator pages, string number, string mode)
    {
        int copies = ticket.CopyCount ?? 1;
        CheckCopies(copies);
        queue.Refresh();
        if (queue.IsOffline || queue.IsPaused || queue.IsInError || queue.IsNotAvailable)
            throw new InvalidOperationException($"打印机“{queue.FullName}”不可用，状态为 {queue.QueueStatus}。");
        var validated = queue.MergeAndValidatePrintTicket(queue.DefaultPrintTicket, ticket).ValidatedPrintTicket;
        if ((validated.CopyCount ?? 1) != copies)
            throw new InvalidOperationException($"打印机“{queue.FullName}”无法按 {copies} 份提交，请修改份数。");

        queue.CurrentJobSettings.Description = $"仓储单据 {number}";
        var writer = PrintQueue.CreateXpsDocumentWriter(queue);
        Exception? error = null;
        bool cancelled = false;
        writer.WritingCancelled += (_, e) => { cancelled = true; error = e.Error; };
        writer.WritingCompleted += (_, e) => { cancelled |= e.Cancelled; error ??= e.Error; };
        writer.Write(pages, validated);
        if (error is not null) throw new InvalidOperationException($"打印写入失败，{error.Message}", error);
        if (cancelled) return $"打印队列已取消作业 · {number} · 请核对队列后再决定是否重试";
        return $"{mode} · {number} · {pages.PageCount} 页 × {copies} 份 · 已提交至 {queue.FullName}";
    }
}

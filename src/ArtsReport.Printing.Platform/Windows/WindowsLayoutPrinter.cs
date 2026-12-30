using System.Drawing.Printing;
using System.Runtime.Versioning;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>将确认过的报表布局逐页绘制到 Windows 打印设备。选机窗口由普通打印的宿主负责。</summary>
/// <param name="discovery">枚举当前账户可用的打印机和默认队列，不更改系统设置。</param>
/// <param name="allowInteractive">当前宿主是否可以等待用户在驱动窗口中选择保存位置或目标应用。</param>
[SupportedOSPlatform("windows")]
internal sealed class WindowsLayoutPrinter(IPrinterDiscovery discovery, bool allowInteractive)
{
    /// <summary>按实际队列名提交一份多页作业，份数由驱动处理。打印调用开始后等待回执，避免重复投递。</summary>
    /// <param name="layout">已按打印用途筛选的布局，提交结束前调用方应保持内容不变。</param>
    /// <param name="name">作业在系统队列中的显示名称。</param>
    /// <param name="options">本次的打印机和份数，未指定目标时要求存在系统默认队列。</param>
    /// <param name="cancellationToken">进入驱动提交之前可以取消。</param>
    /// <returns>保存前取消返回未提交。成功仅说明打印调用已返回，不表示设备已经出纸或文件已经生成。</returns>
    /// <exception cref="PrintException">参数、队列或纸张无效，或 Windows 未能确认作业提交。</exception>
    /// <exception cref="OperationCanceledException">调用方在提交前请求取消。</exception>
    internal async Task<PrintResult> PrintAsync(
        ReportLayoutDocument layout, string name, PrintOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QueuePrintOptions.Validate(options);
        if (layout.Pages.Count == 0) throw new PrintException("报表没有可打印的页面。");

        short copies = checked((short)options.Copies);
        string target = await WindowsQueuePrintBackend.ResolveQueueAsync(discovery, options.PrinterName, cancellationToken)
            .ConfigureAwait(false);

        // Winspool 查询状态和 GDI 提交都可能等待网络设备，必须在同一工作线程上处理文档及回调。
        return await Task.Run(() =>
        {
            using var document = new PrintDocument
            {
                DocumentName = string.IsNullOrWhiteSpace(name) ? "ArtsReport" : name,
                PrintController = new StandardPrintController(),
                // 虚拟打印机自行选择输出文件。PrintToFile 是向文件写入打印机原始数据的独立选项。
                PrinterSettings = new PrinterSettings { PrinterName = target, Copies = copies, PrintToFile = false },
                OriginAtMargins = false
            };
            return Submit(document, layout, copies, cancellationToken);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按当前宿主的交互能力检查队列。允许保存窗口不能绕过设备故障检查。</summary>
    /// <param name="kind">本次提交前读取的队列类型。</param>
    /// <exception cref="PrintException">设备不可用或宿主无法应答驱动窗口，未提交作业。</exception>
    internal void ValidateQueue(WindowsQueueKind kind)
    {
        if (kind == WindowsQueueKind.Unavailable)
            throw new PrintException("打印机不可用或已离线，请检查打印队列、驱动和端口。");
        if (kind == WindowsQueueKind.Interactive && !allowInteractive)
            throw new PrintException("所选打印机可能需要选择保存位置，当前宿主无法显示驱动窗口，请在交互式桌面打印。");
    }

    /// <summary>先校验驱动、份数和所有物理页，再发起一次打印。每个回调只持有当前页的绘图上下文。</summary>
    /// <param name="document">已固定实际设备名的打印文档，虚拟打印机可以自行显示保存窗口。</param>
    /// <param name="layout">准备阶段确定的物理页面，顺序不受逻辑页码重置影响。</param>
    /// <param name="copies">调用方要求的份数，驱动不接受时拒绝整份作业。</param>
    /// <param name="cancellationToken">最终提交前的取消信号。</param>
    /// <returns>驱动接收全部页面后的回执，或请求第一页前明确取消的回执。</returns>
    /// <exception cref="PrintException">目标需要人工操作、份数超过驱动能力或打印调用失败。</exception>
    private PrintResult Submit(PrintDocument document, ReportLayoutDocument layout, short copies, CancellationToken cancellationToken)
    {
        var settings = document.PrinterSettings;
        string target = settings.PrinterName;
        ValidateQueue(WindowsQueueGuard.GetKind(target));
        if (!settings.IsValid) throw new PrintException("所选打印机的驱动无效，未提交作业。");
        if (settings.Copies != copies || copies > settings.MaximumCopies)
            throw new PrintException("当前打印机驱动不支持指定份数，未提交作业。");

        var supported = settings.PaperSizes.Cast<PaperSize>().ToArray();
        var pageSettings = layout.Pages.Select(page =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (paper, landscape) = SelectPaper(page, supported);
            return new PageSettings(settings) { PaperSize = paper, Landscape = landscape, Margins = new Margins(0, 0, 0, 0) };
        }).ToArray();
        // 创建初始设备上下文前先固定首页纸型。各页显式替换设置，横竖混排不能继承上页方向。
        int index = 0;
        bool canceled = false;
        document.DefaultPageSettings = pageSettings[0];
        document.EndPrint += (_, args) => canceled = args.Cancel;
        document.QueryPageSettings += (_, args) => args.PageSettings = pageSettings[index];
        document.PrintPage += (_, args) =>
        {
            var graphics = args.Graphics ?? throw new InvalidOperationException("无法取得打印机绘图上下文。");
            GdiPrintSurface.DrawPage(graphics, layout.Pages[index], args.PageSettings.HardMarginX, args.PageSettings.HardMarginY);
            args.HasMorePages = ++index < pageSettings.Length;
        };

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // 从这里起可能已经出纸。驱动报错时一律不换队列、不改走文件打印，也不自动重试。
            document.Print();
            // 在保存窗口按取消时，驱动可在请求第一页之前结束。已有页面交付后不能断言整份未提交。
            if (canceled && index == 0) return new PrintResult(false, "已取消打印，未提交作业。");
            if (canceled || index != pageSettings.Length) throw new InvalidOperationException("打印机未确认全部页面。");
            return new PrintResult(true, $"已向 Windows 打印队列“{target}”提交 {copies} 份，请确认实际输出。");
        }
        catch (Exception error)
        {
            throw new PrintException($"无法确认 Windows 打印作业是否完整提交，请先检查队列，避免重复打印。{error.Message}", error);
        }
    }

    /// <summary>纸型用纵向尺寸表示，横置由驱动单独处理。允许驱动在毫米换算时产生一个百分之一英寸的舍入差。</summary>
    /// <param name="page">以毫米为单位的实际布局页。</param>
    /// <param name="supported">驱动公布的纸型，命中时保留其原始纸型编号。</param>
    /// <returns>驱动纸型或按原尺寸请求的自定义纸型，以及是否需要横置。</returns>
    /// <exception cref="PrintException">尺寸无法用 Windows 的纸张单位表示。</exception>
    internal static (PaperSize Paper, bool Landscape) SelectPaper(ReportLayoutPage page, IReadOnlyList<PaperSize> supported)
    {
        int width = ToPaperUnits(Math.Min(page.Width, page.Height));
        int height = ToPaperUnits(Math.Max(page.Width, page.Height));
        var paper = supported.FirstOrDefault(size => Math.Abs(size.Width - width) <= 1 && Math.Abs(size.Height - height) <= 1);
        return (paper ?? new PaperSize("ArtsReport", width, height), page.Width > page.Height);
    }

    /// <summary>将毫米转换为百分之一英寸，并确保自定义尺寸转入驱动的有符号短整数（十分之一毫米）时不会溢出。</summary>
    /// <param name="millimeters">单边物理长度，必须为有限正数。</param>
    /// <returns>经过舍入的正整数纸张尺寸。</returns>
    /// <exception cref="PrintException">长度非法、过小或超出驱动表示范围。</exception>
    private static int ToPaperUnits(double millimeters)
    {
        double units = Math.Round(LayoutUnitConverter.MillimetersToPixels(millimeters, 100));
        if (!double.IsFinite(units) || units < 1 || LayoutUnitConverter.PixelsToMillimeters(units, 100) * 10 > short.MaxValue)
            throw new PrintException("报表页面尺寸超出 Windows 打印机可表示的范围，未提交作业。");
        return (int)units;
    }
}

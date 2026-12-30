using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>
/// 按内容类型分别提交报表布局和已有文件，布局作业不经过文件解码器。
/// </summary>
public sealed class PlatformPrintService : IPrintService
{
    private readonly PlatformPrintServiceOptions _options;
    private readonly WindowsShellPrintBackend _windowsBackend = new();
    private readonly CupsPrintBackend _cupsBackend;
    private readonly IPrinterDiscovery _printerDiscovery;

    /// <summary>
    /// 初始化 <see cref="PlatformPrintService"/> 类的新实例。
    /// </summary>
    public PlatformPrintService()
        : this(new PlatformPrintServiceOptions())
    {
    }

    /// <summary>
    /// 初始化 <see cref="PlatformPrintService"/> 类的新实例。
    /// </summary>
    /// <param name="options">平台打印服务选项。</param>
    public PlatformPrintService(PlatformPrintServiceOptions options)
        : this(options, UsesCups ? new CupsPrintBackend() : new WindowsPrinterDiscovery())
    {
    }

    /// <summary>注入平台或宿主的打印机查询适配器；不在构造期间访问系统或网络打印机。</summary>
    /// <param name="options">平台打印选项。</param>
    /// <param name="printerDiscovery">打印机查询入口，便于宿主接入其他平台。</param>
    public PlatformPrintService(PlatformPrintServiceOptions options, IPrinterDiscovery printerDiscovery)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _printerDiscovery = printerDiscovery ?? throw new ArgumentNullException(nameof(printerDiscovery));
        _cupsBackend = printerDiscovery as CupsPrintBackend ?? new CupsPrintBackend();
    }

    /// <summary>桌面 Unix 系统使用 CUPS，其他平台不尝试运行外部命令。</summary>
    internal static bool UsesCups => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <inheritdoc />
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return _options.EnableSystemPrinterDiscovery
            ? _printerDiscovery.GetPrintersAsync(cancellationToken)
            : Task.FromResult<IReadOnlyList<PrinterInfo>>([]);
    }

    /// <inheritdoc />
    public Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateJob(job);

        if (!_options.EnableSystemPrinting)
        {
            string printerName = string.IsNullOrWhiteSpace(job.Options.PrinterName) ? "系统默认队列" : job.Options.PrinterName;
            string placeholderMessage = $"已接收打印任务 {job.Name}，目标打印机 {printerName}。当前平台打印服务处于安全占位模式，未调用系统打印 API。";
            return Task.FromResult(new PrintResult(false, placeholderMessage));
        }

        if (job.ContentKind == PrintJobContentKind.Layout)
        {
            if (OperatingSystem.IsWindows())
                return new WindowsLayoutPrinter(_printerDiscovery, _options.AllowInteractiveQueues).PrintAsync(job.Layout!, job.Name, job.Options, cancellationToken);
            if (UsesCups) return _cupsBackend.PrintLayoutAsync(job.Layout!, job.Name, job.Options, cancellationToken);
        }
        else if (job.ContentKind == PrintJobContentKind.Pdf)
        {
            if (OperatingSystem.IsWindows()) return _windowsBackend.PrintPdfAsync(job, string.IsNullOrWhiteSpace(job.Options.PrinterName) ? "System Default" : job.Options.PrinterName, cancellationToken);
            if (UsesCups) return _cupsBackend.PrintPdfAsync(job, cancellationToken);
        }

        string message = $"当前平台暂未接入 {job.ContentKind} 的系统打印实现，未提交打印任务。";
        return Task.FromResult(new PrintResult(false, message));
    }

    /// <summary>先校验作业输入，即使在安全占位模式也不接受无效文件和份数。</summary>
    /// <param name="job">调用方创建的作业。</param>
    private static void ValidateJob(PrintJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(job.Options);
        if (job.ContentKind == PrintJobContentKind.Layout)
        {
            if (job.Layout is not { Pages.Count: > 0 }) throw new PrintException("报表打印任务缺少可打印的布局页。");
            QueuePrintOptions.Validate(job.Options);
            return;
        }
        if (string.IsNullOrWhiteSpace(job.FilePath))
        {
            throw new PrintException("打印任务未设置文件路径。");
        }

        if (!File.Exists(job.FilePath))
        {
            throw new PrintException($"待打印文件不存在：{job.FilePath}");
        }

        if (job.Options.Copies <= 0)
        {
            throw new PrintException("打印份数必须大于 0。");
        }
    }
}

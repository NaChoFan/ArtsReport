using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>
/// 提供跨平台打印服务初版实现。
/// </summary>
public sealed class PlatformPrintService : IPrintService
{
    private readonly PlatformPrintServiceOptions _options;
    private readonly WindowsShellPrintBackend _windowsBackend = new();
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
        : this(options, new WindowsPrinterDiscovery())
    {
    }

    /// <summary>注入平台或宿主的打印机查询适配器；不在构造期间访问系统或网络打印机。</summary>
    /// <param name="options">平台打印选项。</param>
    /// <param name="printerDiscovery">打印机查询入口，便于宿主接入其他平台。</param>
    public PlatformPrintService(PlatformPrintServiceOptions options, IPrinterDiscovery printerDiscovery)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _printerDiscovery = printerDiscovery ?? throw new ArgumentNullException(nameof(printerDiscovery));
    }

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

        string printerName = string.IsNullOrWhiteSpace(job.Options.PrinterName)
            ? "System Default"
            : job.Options.PrinterName;

        if (!_options.EnableSystemPrinting)
        {
            string placeholderMessage = $"已接收打印任务 {job.Name}，目标打印机 {printerName}。当前平台打印服务处于安全占位模式，未调用系统打印 API。";
            return Task.FromResult(new PrintResult(false, placeholderMessage));
        }

        if (job.ContentKind == PrintJobContentKind.Pdf && _windowsBackend.IsSupported)
        {
            return _windowsBackend.PrintPdfAsync(job, printerName, cancellationToken);
        }

        string message = $"已接收打印任务 {job.Name}，目标打印机 {printerName}。当前平台暂未接入 {job.ContentKind} 的系统打印实现。";
        return Task.FromResult(new PrintResult(false, message));
    }

    private static void ValidateJob(PrintJob job)
    {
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

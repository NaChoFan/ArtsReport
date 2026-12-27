using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>
/// 包含打印服务测试。
/// </summary>
public sealed class PrintingTests
{
    /// <summary>
    /// 验证平台打印服务通过查询适配器返回设备，不依赖测试机的真实驱动或占位列表。
    /// </summary>
    [Fact]
    public async Task PlatformPrintServiceReturnsDefaultPrinter()
    {
        IReadOnlyList<PrinterInfo> printers = await new PlatformPrintService(new(), new TestPrinterDiscovery()).GetPrintersAsync();

        PrinterInfo printer = Assert.Single(printers);
        Assert.True(printer.IsDefault);
    }

    /// <summary>
    /// 验证打印任务会校验文件存在。
    /// </summary>
    [Fact]
    public async Task PlatformPrintServiceValidatesFilePath()
    {
        PlatformPrintService service = new();
        PrintJob job = new() { FilePath = "missing.pdf" };

        await Assert.ThrowsAsync<PrintException>(() => service.PrintAsync(job));
    }

    /// <summary>
    /// 验证关闭系统打印时只进行参数校验并返回安全占位结果。
    /// </summary>
    [Fact]
    public async Task PlatformPrintServiceSupportsSafePlaceholderMode()
    {
        string pdfPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");
        await File.WriteAllTextAsync(pdfPath, "%PDF-1.4");

        try
        {
            PlatformPrintService service = new(new PlatformPrintServiceOptions
            {
                EnableSystemPrinting = false,
            });

            PrintResult result = await service.PrintAsync(new PrintJob
            {
                Name = "安全占位打印",
                FilePath = pdfPath,
            });

            Assert.False(result.Success);
            Assert.Contains("安全占位模式", result.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(pdfPath);
        }
    }

    private sealed class TestPrinterDiscovery : IPrinterDiscovery
    {
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PrinterInfo>>([new() { Name = "测试打印机", IsDefault = true, Status = "Unknown" }]);
    }
}

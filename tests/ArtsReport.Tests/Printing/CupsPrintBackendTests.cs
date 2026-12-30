using System.ComponentModel;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>用进程替身验证 CUPS 参数、队列状态和失败语义。所有平台均不启动系统打印程序。</summary>
public sealed class CupsPrintBackendTests
{
    /// <summary>使用默认打印机时不指定目标，保留系统回执里的实际队列和作业号。</summary>
    [Fact]
    public async Task DefaultQueueUsesCupsResolutionAndActualReceipt()
    {
        string path = Path.GetFullPath("-o 库存 & 统计.pdf");
        var backend = new CupsPrintBackend((start, _) =>
        {
            Assert.Equal("lp", Path.GetFileName(start.FileName));
            Assert.False(start.UseShellExecute);
            Assert.Equal(new[] { "-n", "1", "-t", "ArtsReport", "--", path }, start.ArgumentList);
            return Task.FromResult((0, "request id is Office-A-52 (1 file(s))\n", ""));
        });
        var result = await backend.PrintPdfAsync(new PrintJob { FilePath = path }, CancellationToken.None);
        Assert.True(result.Success);
        Assert.Contains("Office-A-52", result.Message);
        Assert.Contains("不代表已出纸", result.Message);
    }

    /// <summary>显式队列与份数各占独立参数，临时文件内容完整并在结果返回前释放。</summary>
    [Fact]
    public async Task StreamUsesSelectedQueueAndDeletesPrivateCopy()
    {
        string? path = null;
        byte[] content = "%PDF-1.7\ntest\n%%EOF"u8.ToArray();
        using var pdf = new MemoryStream(content);
        var backend = new CupsPrintBackend((start, _) =>
        {
            path = start.ArgumentList[^1];
            Assert.Equal(new[] { "-d", "Office/票据", "-n", "3", "-t", "ArtsReport", "--", path }, start.ArgumentList);
            Assert.True(Path.IsPathFullyQualified(path));
            using var copy = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var actual = new byte[content.Length];
            copy.ReadExactly(actual);
            Assert.Equal(content, actual);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            return Task.FromResult((0, "request id is Office-2 (1 file(s))", ""));
        });
        var result = await backend.SubmitAsync(pdf, "Office/票据", 3, CancellationToken.None);
        Assert.True(result.Success);
        Assert.NotNull(path);
        Assert.False(File.Exists(path));
        Assert.True(pdf.CanRead);
    }

    /// <summary>失败时确保临时文件清理，未将客户程序的原始路径或文本暴露给代理。</summary>
    [Fact]
    public async Task FailedSubmissionIsNotRetried()
    {
        int calls = 0;
        string? path = null;
        using var pdf = new MemoryStream("%PDF-1.7"u8.ToArray());
        var backend = new CupsPrintBackend((start, _) =>
        {
            calls++;
            path = start.ArgumentList[^1];
            return Task.FromResult((1, "", "lp: Confidential/path"));
        });
        var error = await Assert.ThrowsAsync<PrintException>(() => backend.SubmitAsync(pdf, "Office", 2, CancellationToken.None));
        Assert.Contains("退出码 1", error.Message);
        Assert.DoesNotContain("Confidential", error.Message);
        Assert.Equal(1, calls);
        Assert.False(File.Exists(path));
    }

    /// <summary>队列列表默认项置顶，不将故障描述当作队列，不把可见误认为在线。</summary>
    [Fact]
    public async Task DiscoveryUsesFixedMessageLanguageAndDeduplicates()
    {
        var backend = new CupsPrintBackend((start, _) =>
        {
            Assert.Equal("lpstat", Path.GetFileName(start.FileName));
            Assert.Equal(new[] { "-p", "-d" }, start.ArgumentList);
            Assert.Equal("C", start.Environment["LC_ALL"]);
            Assert.Equal("C", start.Environment["LANG"]);
            return Task.FromResult((0, "printer A is idle.\nprinter a is idle.\nprinter B disabled since today -\n\tprinter reason unknown\nsystem default destination: B\n", ""));
        });
        var printers = await backend.GetPrintersAsync();
        Assert.Equal(new[] { "B", "A" }, printers.Select(printer => printer.Name));
        Assert.True(printers[0].IsDefault);
        Assert.False(printers[1].IsDefault);
        Assert.All(printers, printer => Assert.Equal("Unknown", printer.Status));
    }

    /// <summary>无默认队列不应选中第一台打印机，无设备时返回空集合。</summary>
    [Fact]
    public async Task DiscoveryDoesNotInventDefaultOrFakeDevices()
    {
        var backend = new CupsPrintBackend((_, _) => Task.FromResult((0, "printer A is idle.\nno system default destination\n", "")));
        var printer = Assert.Single(await backend.GetPrintersAsync());
        Assert.False(printer.IsDefault);
        var empty = new CupsPrintBackend((_, _) => Task.FromResult((1, "no system default destination\n", "lpstat: No destinations added.\n")));
        Assert.Empty(await empty.GetPrintersAsync());
    }

    /// <summary>服务故障和客户端缺失均须明确告知，不能误报无设备或成功受理。</summary>
    [Fact]
    public async Task MissingClientAndSchedulerFailuresAreExplicit()
    {
        var unavailable = new CupsPrintBackend((_, _) => Task.FromResult((1, "", "lpstat: Scheduler is not running.")));
        var missing = new CupsPrintBackend((_, _) => throw new Win32Exception(2));
        var unknown = new CupsPrintBackend((_, _) => Task.FromResult((0, "不可识别的队列输出", "")));
        await Assert.ThrowsAsync<PrintException>(() => unknown.GetPrintersAsync());
        var serviceError = await Assert.ThrowsAsync<PrintException>(() => unavailable.GetPrintersAsync());
        Assert.Contains("lpstat 退出码", serviceError.Message);
        var clientError = await Assert.ThrowsAsync<PrintException>(() => missing.GetPrintersAsync());
        Assert.Contains("安装", clientError.Message);
        await Assert.ThrowsAsync<PrintException>(() => missing.PrintPdfAsync(new PrintJob { FilePath = "demo.pdf" }, CancellationToken.None));
    }

    /// <summary>预取消、空输入、无效队列和不能落实的选项均不能启动客户端。</summary>
    [Fact]
    public async Task RejectedInputNeverStartsClient()
    {
        var backend = new CupsPrintBackend((_, _) => throw new InvalidOperationException("不应启动客户端。"));
        var canceled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backend.GetPrintersAsync(canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backend.PrintPdfAsync(new PrintJob(), canceled));
        await Assert.ThrowsAsync<PrintException>(() => backend.SubmitAsync(Stream.Null, "A", 1, CancellationToken.None));
        await Assert.ThrowsAsync<PrintException>(() => backend.PrintPdfAsync(
            new PrintJob { Options = new() { PrinterName = "-h" } }, CancellationToken.None));
        await Assert.ThrowsAsync<PrintException>(() => backend.PrintPdfAsync(
            new PrintJob { Options = new() { Duplex = true } }, CancellationToken.None));
    }
}

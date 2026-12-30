using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>用内存接收器检查普通和静默打印的路由，不向真实驱动提交任何文件。</summary>
public sealed class WindowsQueuePrintBackendTests
{
    /// <summary>按默认标记或指定名称选中队列，保持数据和份数，仅发送一次。</summary>
    /// <param name="requested">对话框选中的名称，空值表示静默使用系统默认队列。</param>
    /// <param name="expected">实际枚举到的打印机名称。</param>
    [Theory]
    [InlineData(null, "默认设备")]
    [InlineData("  ", "默认设备")]
    [InlineData("hp Laser", "HP Laser")]
    public async Task UsesExactQueueAndWaitsForSubmission(string? requested, string expected)
    {
        var discovery = new QueueDiscoveryStub(new PrinterInfo { Name = "HP Laser" },
            new PrinterInfo { Name = "默认设备", IsDefault = true });
        int calls = 0;
        byte[] data = "%PDF-1.7\n示例"u8.ToArray();
        var backend = new WindowsQueuePrintBackend(discovery, async (stream, name, copies, token) =>
        {
            calls++;
            Assert.Equal(expected, name);
            Assert.Equal(2, copies);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, token);
            Assert.Equal(data, buffer.ToArray());
        });
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, data);
            var result = await backend.PrintPdfAsync(new()
            {
                FilePath = path, Options = new() { PrinterName = requested, Copies = 2 }
            }, CancellationToken.None);
            Assert.True(result.Success);
            Assert.Contains(expected, result.Message);
            Assert.Equal(1, calls);
        }
        finally { File.Delete(path); }
    }

    /// <summary>指定目标丢失时不得切换到默认设备，无默认设备时不得选择第一台。</summary>
    /// <param name="requested">缺失的设备名，或空值表示系统无默认打印机。</param>
    [Theory]
    [InlineData("已移除")]
    [InlineData(null)]
    public async Task MissingTargetNeverFallsBack(string? requested)
    {
        var discovery = new QueueDiscoveryStub(new PrinterInfo { Name = "其他设备", IsDefault = requested is not null });
        var backend = new WindowsQueuePrintBackend(discovery, (_, _, _, _) => throw new InvalidOperationException());
        var error = await Assert.ThrowsAsync<PrintException>(() => backend.PrintPdfAsync(
            new() { Options = new() { PrinterName = requested } }, CancellationToken.None));
        Assert.Contains(requested is null ? "默认" : "所选", error.Message);
    }

    /// <summary>预取消和非法选项都必须先于队列查询。</summary>
    [Fact]
    public async Task CancellationAndOptionsPrecedeDiscovery()
    {
        var discovery = new QueueDiscoveryStub();
        var backend = new WindowsQueuePrintBackend(discovery, (_, _, _, _) => throw new InvalidOperationException());
        var job = new PrintJob { Options = new() { Duplex = true } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backend.PrintPdfAsync(job, new CancellationToken(true)));
        await Assert.ThrowsAsync<PrintException>(() => backend.PrintPdfAsync(job, CancellationToken.None));
        Assert.Equal(0, discovery.Calls);
    }
}

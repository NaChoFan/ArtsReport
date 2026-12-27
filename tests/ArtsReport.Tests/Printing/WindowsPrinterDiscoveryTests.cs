using System.Runtime.InteropServices;
using System.Text;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>真实设备查询、UTF16缓冲区边界与状态真实性；所有测试只查询或使用内存夹具，绝不提交打印任务。</summary>
public sealed class WindowsPrinterDiscoveryTests
{
    /// <summary>中文/网络队列名、默认标记、排序和去重不依赖本机安装驱动，不把Level4枚举当作Ready。</summary>
    [Fact]
    public void NativeBufferPreservesNamesDefaultFlagAndUnknownStatus()
    {
        using var buffer = new PrinterBuffer(["打印机甲", "队列乙", "打印机甲", "\\\\server\\报表打印机"]);
        var printers = WindowsPrinterDiscovery.ParseBuffer(buffer.Pointer, buffer.Size, 4, "队列乙");
        Assert.Equal(3, printers.Count); Assert.Equal("队列乙", printers[0].Name); Assert.True(printers[0].IsDefault);
        Assert.Single(printers.Where(printer => printer.IsDefault)); Assert.All(printers, printer => Assert.Equal("Unknown", printer.Status));
        Assert.Contains(printers, printer => printer.Name == "\\\\server\\报表打印机");
    }

    /// <summary>未配置默认设备仍可枚举，不能擅自把第一台标为默认。</summary>
    [Fact]
    public void NoDefaultPrinterDoesNotInventOne()
    {
        using var buffer = new PrinterBuffer(["Alpha", "Beta"]);
        Assert.All(WindowsPrinterDiscovery.ParseBuffer(buffer.Pointer, buffer.Size, 2, null), printer => Assert.False(printer.IsDefault));
    }

    /// <summary>系统无设备应返回空列表，不制造System Default占位项。</summary>
    [Fact]
    public void EmptySystemInventoryRemainsEmpty() => Assert.Empty(WindowsPrinterDiscovery.ParseBuffer(0, 0, 0, null));

    /// <summary>截断数组、空指针、越界/结构区/奇数地址不能被当作UTF16名称读取。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void MalformedNativeBuffersFailWithoutOutOfBoundsReads(int kind)
    {
        using var buffer = new PrinterBuffer(["Test"]);
        if (kind == 0) { Assert.Throws<PrintException>(() => WindowsPrinterDiscovery.ParseBuffer(buffer.Pointer, 1, 1, null)); return; }
        nint pointer = kind switch { 1 => 0, 2 => buffer.Pointer + checked((int)buffer.Size), 3 => buffer.Pointer, _ => buffer.Pointer + PrinterBuffer.Stride + 1 };
        Marshal.WriteIntPtr(buffer.Pointer, pointer);
        Assert.Throws<PrintException>(() => WindowsPrinterDiscovery.ParseBuffer(buffer.Pointer, buffer.Size, 1, null));
    }

    /// <summary>字符串缺少终止符不得读到其他堆区域。</summary>
    [Fact]
    public void UnterminatedNameFailsInsideKnownAllocation()
    {
        using var buffer = new PrinterBuffer(["Test"]); Marshal.WriteInt16(buffer.Pointer, checked((int)buffer.Size - 2), 65);
        Assert.Throws<PrintException>(() => WindowsPrinterDiscovery.ParseBuffer(buffer.Pointer, buffer.Size, 1, null));
    }

    /// <summary>显式关闭发现返回空集合，不触发宿主查询器。</summary>
    [Fact]
    public async Task DisabledDiscoveryDoesNotCallProviderOrReturnFakeDevice()
    {
        var discovery = new RecordingDiscovery(); var service = new PlatformPrintService(new() { EnableSystemPrinterDiscovery = false }, discovery);
        Assert.Empty(await service.GetPrintersAsync()); Assert.Equal(0, discovery.Calls);
    }

    /// <summary>查询失败必须传播，不能降级为Ready占位列表。</summary>
    [Fact]
    public async Task ProviderFailureIsNotHidden()
    {
        var service = new PlatformPrintService(new(), new RecordingDiscovery { Fail = true });
        await Assert.ThrowsAsync<PrintException>(() => service.GetPrintersAsync());
    }

    /// <summary>预取消在调用平台查询器之前传播。</summary>
    [Fact]
    public async Task PreCanceledDiscoveryDoesNotTouchSystem()
    {
        var discovery = new RecordingDiscovery(); var service = new PlatformPrintService(new(), discovery); using CancellationTokenSource cancellation = new(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetPrintersAsync(cancellation.Token)); Assert.Equal(0, discovery.Calls);
    }

    /// <summary>仅Windows执行真实只读查询；结果允许为空，Level4不声称设备在线，不触发系统打印。</summary>
    [Fact]
    public async Task WindowsInventoryUsesReadOnlySystemDiscovery()
    {
        if (!OperatingSystem.IsWindows()) return;
        var printers = await new PlatformPrintService().GetPrintersAsync();
        Assert.All(printers, printer => { Assert.False(string.IsNullOrWhiteSpace(printer.Name)); Assert.Equal("Unknown", printer.Status); });
        Assert.True(printers.Count(printer => printer.IsDefault) <= 1);
    }

    private sealed class RecordingDiscovery : IPrinterDiscovery
    {
        public int Calls { get; private set; }
        public bool Fail { get; init; }
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Fail ? Task.FromException<IReadOnlyList<PrinterInfo>>(new PrintException("测试：查询失败")) : Task.FromResult<IReadOnlyList<PrinterInfo>>([]);
        }
    }

    private sealed class PrinterBuffer : IDisposable
    {
        public static int Stride => IntPtr.Size == 8 ? 24 : 12;
        public nint Pointer { get; }
        public uint Size { get; }
        public PrinterBuffer(string[] names)
        {
            int length = names.Length * Stride + names.Sum(name => Encoding.Unicode.GetByteCount(name + '\0'));
            Pointer = Marshal.AllocHGlobal(length); Size = checked((uint)length); Marshal.Copy(new byte[length], 0, Pointer, length);
            int offset = names.Length * Stride;
            for (int index = 0; index < names.Length; index++)
            {
                byte[] bytes = Encoding.Unicode.GetBytes(names[index] + '\0');
                Marshal.WriteIntPtr(Pointer, index * Stride, Pointer + offset); Marshal.Copy(bytes, 0, Pointer + offset, bytes.Length); offset += bytes.Length;
            }
        }
        public void Dispose() => Marshal.FreeHGlobal(Pointer);
    }
}

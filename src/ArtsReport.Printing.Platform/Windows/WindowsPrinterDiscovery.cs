using System.ComponentModel;
using System.Runtime.InteropServices;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>使用Winspool Level4读取本机队列和当前用户连接；不查询远程设备在线状态，也不创建打印任务。</summary>
internal sealed class WindowsPrinterDiscovery : IPrinterDiscovery
{
    private const int InsufficientBuffer = 122;
    private const uint MaximumBytes = 16 * 1024 * 1024;

    /// <inheritdoc />
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PrintException("当前平台尚未接入真实打印机枚举，请由宿主注入IPrinterDiscovery；不能返回占位设备冒充成功。");
        // Winspool为同步API，转到工作线程，避免阻塞桌面UI；令牌在各调用边界检查，不能强行终止系统调用。
        return Task.Run(() => Read(cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<PrinterInfo> Read(CancellationToken cancellationToken)
    {
        string? defaultName = ReadDefaultPrinter(cancellationToken);
        uint capacity = 0;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            nint buffer = capacity == 0 ? 0 : Marshal.AllocHGlobal(checked((int)capacity));
            try
            {
                bool success = EnumPrinters(6, null, 4, buffer, capacity, out uint needed, out uint returned);
                int error = success ? 0 : Marshal.GetLastWin32Error();
                cancellationToken.ThrowIfCancellationRequested();
                if (success)
                {
                    var result = ParseBuffer(buffer, capacity, returned, defaultName);
                    cancellationToken.ThrowIfCancellationRequested(); return result;
                }
                if (error != InsufficientBuffer) throw Failure("枚举打印机", error);
                if (needed <= capacity || needed > MaximumBytes) throw new PrintException("打印机枚举返回的缓冲区大小无效或超过16MiB限制。");
                capacity = needed;
            }
            finally { if (buffer != 0) Marshal.FreeHGlobal(buffer); }
        }
        throw new PrintException("打印机列表持续变化，已停止重试，请稍后重新查询。");
    }

    private static string? ReadDefaultPrinter(CancellationToken cancellationToken)
    {
        uint characters = 0;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            uint allocated = characters;
            if (allocated > 65536) throw new PrintException("默认打印机名称长度超出限制。");
            nint buffer = allocated == 0 ? 0 : Marshal.AllocHGlobal(checked((int)allocated * 2));
            try
            {
                bool success = GetDefaultPrinter(buffer, ref characters);
                int error = success ? 0 : Marshal.GetLastWin32Error();
                cancellationToken.ThrowIfCancellationRequested();
                if (success) return buffer == 0 ? null : ReadBoundedName(buffer, buffer, allocated * 2);
                if (error == 2) return null; // ERROR_FILE_NOT_FOUND：当前用户没有默认打印机。
                if (error != InsufficientBuffer) throw Failure("查询默认打印机", error);
                if (characters <= allocated) throw new PrintException("默认打印机名称缓冲区未增长，无法安全重试。");
            }
            finally { if (buffer != 0) Marshal.FreeHGlobal(buffer); }
        }
        throw new PrintException("默认打印机持续变化，已停止重试。");
    }

    /// <summary>只读取返回缓冲区内的结构和UTF16字符串，拒绝截断数组、越界指针和缺少终结符。</summary>
    internal static IReadOnlyList<PrinterInfo> ParseBuffer(nint buffer, uint size, uint count, string? defaultName)
    {
        int stride = Marshal.SizeOf<NativePrinterInfo4>();
        if (count == 0) return [];
        if (buffer == 0 || count > size / stride) throw new PrintException("打印机枚举结构超出返回缓冲区。");
        List<PrinterInfo> printers = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < count; index++)
        {
            var item = Marshal.PtrToStructure<NativePrinterInfo4>(buffer + index * stride);
            string name = ReadBoundedName(item.PrinterName, buffer, size, checked((int)count * stride));
            if (string.IsNullOrWhiteSpace(name)) throw new PrintException("系统返回了空打印机名称。");
            if (names.Add(name)) printers.Add(new() { Name = name, IsDefault = string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase), Status = "Unknown" });
        }
        return printers.OrderByDescending(printer => printer.IsDefault).ThenBy(printer => printer.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string ReadBoundedName(nint pointer, nint buffer, uint size, int minimumOffset = 0)
    {
        long offset = pointer.ToInt64() - buffer.ToInt64();
        if (pointer == 0 || offset < minimumOffset || offset > size - 2L || (offset & 1) != 0) throw new PrintException("打印机名称指针超出返回缓冲区字符串区域。");
        int maximum = checked((int)((size - offset) / 2));
        for (int length = 0; length < maximum; length++)
            if (Marshal.ReadInt16(pointer, length * 2) == 0) return Marshal.PtrToStringUni(pointer, length) ?? string.Empty;
        throw new PrintException("打印机名称缺少UTF16终结符。");
    }

    private static PrintException Failure(string operation, int error) => new($"{operation}失败（Win32 {error}）：{new Win32Exception(error).Message}");

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePrinterInfo4
    {
        public nint PrinterName;
        public nint ServerName;
        public uint Attributes;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumPrinters(uint flags, string? name, uint level, nint buffer, uint bufferSize, out uint needed, out uint returned);

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDefaultPrinter(nint buffer, ref uint characters);
}

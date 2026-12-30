using System.Runtime.InteropServices;

namespace ArtsReport.Printing.Platform;

/// <summary>提交前读取 Winspool 队列快照，区分设备故障和驱动需要用户选择输出位置的情况。</summary>
internal static class WindowsQueueGuard
{
    // PRINTER_INFO_2 的前 13 个字段为本机指针；随后是 Attributes、优先级、起止时间以及 Status。
    private const int PointerCount = 13;
    private const int WorkOfflineOrFax = 0x400 | 0x4000;
    private const int RequiresOperator = 0xFF | 0x800 | 0x1000 | 0x40000 | 0x100000 | 0x400000;

    /// <summary>只查询已由本机枚举确认的队列。查询失败时不尝试替代设备。</summary>
    /// <param name="name">本机枚举返回的实际队列名。</param>
    /// <returns>本次提交需要的交互条件，无法获取完整快照时返回不可用。</returns>
    internal static WindowsQueueKind GetKind(string name)
    {
        if (!OpenPrinterW(name, out var handle, 0)) return WindowsQueueKind.Unavailable;
        try
        {
            GetPrinterW(handle, 2, 0, 0, out int size);
            int attributesOffset = PointerCount * IntPtr.Size;
            if (size < attributesOffset + 32 || size > 8 * 1024 * 1024) return WindowsQueueKind.Unavailable;
            nint data = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetPrinterW(handle, 2, data, size, out _)) return WindowsQueueKind.Unavailable;
                int attributes = Marshal.ReadInt32(data, attributesOffset);
                int status = Marshal.ReadInt32(data, attributesOffset + 5 * sizeof(int));
                string? ports = Marshal.PtrToStringUni(Marshal.ReadIntPtr(data, 3 * IntPtr.Size));
                string? driver = Marshal.PtrToStringUni(Marshal.ReadIntPtr(data, 4 * IntPtr.Size));
                return Classify(attributes, status, ports, driver);
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        finally { ClosePrinter(handle); }
    }

    /// <summary>先排除异常队列，再根据所有端口和驱动标识判断能否在无界面宿主中提交。</summary>
    /// <param name="attributes">PRINTER_INFO_2 的 Attributes，包含脱机使用和传真属性。</param>
    /// <param name="status">PRINTER_INFO_2 的 Status，包含暂停、离线和需人工处理等状态。</param>
    /// <param name="ports">打印池中以逗号分隔的全部端口，不能为空。</param>
    /// <param name="driver">驱动名，重命名打印机不会改变此标识。</param>
    /// <returns>不可用、可直接提交或可能弹出驱动窗口的队列类型。</returns>
    internal static WindowsQueueKind Classify(int attributes, int status, string? ports, string? driver)
    {
        if ((attributes & WorkOfflineOrFax) != 0 || (status & RequiresOperator) != 0
            || string.IsNullOrWhiteSpace(ports) || string.IsNullOrWhiteSpace(driver)
            || driver.Contains("Fax", StringComparison.OrdinalIgnoreCase))
            return WindowsQueueKind.Unavailable;

        // 打印池的任一端口都可能接收作业，遇到交互端口后仍要检查其余端口是否有效。
        bool interactive = driver.Contains("PDF", StringComparison.OrdinalIgnoreCase)
            || driver.Contains("XPS Document Writer", StringComparison.OrdinalIgnoreCase)
            || driver.Contains("OneNote", StringComparison.OrdinalIgnoreCase);
        foreach (string port in ports.Split(','))
        {
            string key = port.Trim().TrimEnd(':').ToUpperInvariant();
            if (key is "" or "NUL" or "FAX" or "SHRFAX") return WindowsQueueKind.Unavailable;
            if (key is "FILE" or "PORTPROMPT" or "XPSPORT") interactive = true;
        }
        return interactive ? WindowsQueueKind.Interactive : WindowsQueueKind.Direct;
    }

    /// <summary>以当前用户权限打开队列，默认只使用打印权限。</summary>
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool OpenPrinterW(string name, out nint handle, nint defaults);

    /// <summary>读取同一作业提交前的队列快照，两次调用之间大小变化也按查询失败处理。</summary>
    [DllImport("winspool.drv", ExactSpelling = true)]
    private static extern bool GetPrinterW(nint handle, int level, nint buffer, int size, out int required);

    /// <summary>不论查询是否成功均释放队列句柄。</summary>
    [DllImport("winspool.drv", ExactSpelling = true)]
    private static extern bool ClosePrinter(nint handle);
}

namespace ArtsReport.Printing.Platform;

/// <summary>
/// 表示平台打印服务选项。
/// </summary>
public sealed class PlatformPrintServiceOptions
{
    /// <summary>Windows 原生库按模块目录定位随包交付的工作进程。托管应用沿用应用目录。</summary>
    internal string WorkerBaseDirectory { get; init; } = AppContext.BaseDirectory;

    /// <summary>Windows 报表作业只有在交互桌面才能等待驱动的保存窗口。无界面入口即使由桌面启动也应关闭此能力。</summary>
    internal bool AllowInteractiveQueues { get; init; } = Environment.UserInteractive;

    /// <summary>
    /// 获取或设置是否启用系统打印。关闭时只进行参数校验并返回安全占位结果。
    /// </summary>
    public bool EnableSystemPrinting { get; set; } = true;

    /// <summary>
    /// 获取或设置是否启用真实打印机枚举；关闭返回空列表，失败明确诊断，不制造默认Ready设备。
    /// </summary>
    public bool EnableSystemPrinterDiscovery { get; set; } = true;
}

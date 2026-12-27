namespace ArtsReport.Printing.Platform;

/// <summary>
/// 表示平台打印服务选项。
/// </summary>
public sealed class PlatformPrintServiceOptions
{
    /// <summary>
    /// 获取或设置是否启用系统打印。关闭时只进行参数校验并返回安全占位结果。
    /// </summary>
    public bool EnableSystemPrinting { get; set; } = true;

    /// <summary>
    /// 获取或设置是否启用真实打印机枚举；关闭返回空列表，失败明确诊断，不制造默认Ready设备。
    /// </summary>
    public bool EnableSystemPrinterDiscovery { get; set; } = true;
}

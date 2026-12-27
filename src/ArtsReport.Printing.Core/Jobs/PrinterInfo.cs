namespace ArtsReport.Printing.Core;

/// <summary>
/// 表示打印机信息。
/// </summary>
public sealed class PrinterInfo
{
    /// <summary>
    /// 获取或设置打印机名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置是否为默认打印机。
    /// </summary>
    public bool IsDefault { get; set; }

    /// <summary>
    /// 获取或设置打印机状态描述。
    /// </summary>
    public string Status { get; set; } = "Unknown";
}

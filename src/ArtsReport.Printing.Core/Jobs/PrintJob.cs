namespace ArtsReport.Printing.Core;

/// <summary>
/// 表示一个报表打印任务。
/// </summary>
public sealed class PrintJob
{
    /// <summary>
    /// 获取或设置打印任务名称。
    /// </summary>
    public string Name { get; set; } = "ArtsReport Print Job";

    /// <summary>
    /// 获取或设置待打印文件路径。
    /// </summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置待打印内容类型。
    /// </summary>
    public PrintJobContentKind ContentKind { get; set; } = PrintJobContentKind.Pdf;

    /// <summary>
    /// 获取或设置打印选项。
    /// </summary>
    public PrintOptions Options { get; set; } = new();
}

using System.Text.Json.Serialization;
using ArtsReport.Layout;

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

    /// <summary>获取或设置已按打印用途筛选的布局。只在进程内传递，不作为打印代理的文件协议字段。</summary>
    [JsonIgnore]
    public ReportLayoutDocument? Layout { get; set; }

    /// <summary>
    /// 获取或设置待打印内容类型。
    /// </summary>
    public PrintJobContentKind ContentKind { get; set; } = PrintJobContentKind.Pdf;

    /// <summary>
    /// 获取或设置打印选项。
    /// </summary>
    public PrintOptions Options { get; set; } = new();
}

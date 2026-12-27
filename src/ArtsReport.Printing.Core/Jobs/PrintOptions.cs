namespace ArtsReport.Printing.Core;

/// <summary>
/// 表示打印选项。
/// </summary>
public sealed class PrintOptions
{
    /// <summary>
    /// 获取或设置目标打印机名称。为空时使用默认打印机。
    /// </summary>
    public string? PrinterName { get; set; }

    /// <summary>
    /// 获取或设置打印份数。
    /// </summary>
    public int Copies { get; set; } = 1;

    /// <summary>
    /// 获取或设置页码范围，例如 1-3,5。
    /// </summary>
    public string? PageRange { get; set; }

    /// <summary>
    /// 获取或设置是否双面打印。
    /// </summary>
    public bool Duplex { get; set; }

    /// <summary>
    /// 获取或设置纸张名称。
    /// </summary>
    public string? PaperName { get; set; }

    /// <summary>
    /// 获取或设置打印方向。
    /// </summary>
    public PrintOrientation Orientation { get; set; } = PrintOrientation.Auto;
}

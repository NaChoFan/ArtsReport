namespace ArtsReport.Printing.Core;

/// <summary>
/// 定义打印任务内容类型。
/// </summary>
public enum PrintJobContentKind
{
    /// <summary>
    /// PDF 文件。
    /// </summary>
    Pdf,

    /// <summary>
    /// 图片文件。
    /// </summary>
    Image,

    /// <summary>
    /// HTML 文件。
    /// </summary>
    Html,

    /// <summary>已完成分页和打印筛选的报表布局，无需中间文件。</summary>
    Layout,
}

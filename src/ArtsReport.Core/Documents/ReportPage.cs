namespace ArtsReport.Core;

/// <summary>
/// 表示报表中的一个页面定义，包含页面设置和页面上的报表带。
/// </summary>
public sealed class ReportPage
{
    /// <summary>
    /// 获取或设置页面唯一标识。
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 获取或设置页面名称。
    /// </summary>
    public string Name { get; set; } = "Page1";

    /// <summary>
    /// 获取或设置页面设置。
    /// </summary>
    public PageSettings Settings { get; set; } = new();

    /// <summary>
    /// 获取或设置页面中的报表带集合。
    /// </summary>
    public List<ReportBand> Bands { get; set; } = [];

    /// <summary>
    /// 获取或设置页面水印配置；为空或未启用时不输出水印。
    /// </summary>
    public ReportWatermark? Watermark { get; set; }

    /// <summary>
    /// 获取或设置页面级大纲标题表达式，用于生成 PDF 书签树与 Web 查看器目录。
    /// </summary>
    public string? OutlineExpression { get; set; }

    /// <summary>
    /// 获取或设置首页报表标题是否位于页眉之前；默认 false 保持既有先页眉后标题行为。
    /// </summary>
    public bool TitleBeforeHeader { get; set; }

    /// <summary>获取或设置是否在前一张同尺寸、尚未封底的纸上接续正文。无法容纳时正常换纸。</summary>
    public bool PrintOnPreviousPage { get; set; }

    /// <summary>
    /// 获取或设置该页面是否参与布局输出；默认 true。
    /// </summary>
    public bool Visible { get; set; } = true;
}

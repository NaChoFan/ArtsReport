namespace ArtsReport.Layout;

/// <summary>
/// 表示完成布局的一页报表。
/// </summary>
public sealed class ReportLayoutPage
{
    /// <summary>断打首页的保护边界，单位为毫米。输出端必须裁掉边界上方的所有图元，普通页为空。</summary>
    public double? ContinuationTop { get; internal set; }

    /// <summary>
    /// 获取或设置页码，从 1 开始。
    /// </summary>
    public int PageNumber { get; set; }

    /// <summary>
    /// 获取或设置可由分组重置的逻辑页码，从 1 开始；PageNumber 始终保留布局文档中的绝对顺序。
    /// </summary>
    public int LogicalPageNumber { get; set; }

    /// <summary>
    /// 获取或设置页面宽度，单位为毫米。
    /// </summary>
    public double Width { get; set; }

    /// <summary>
    /// 获取或设置页面高度，单位为毫米。
    /// </summary>
    public double Height { get; set; }

    /// <summary>
    /// 获取或设置布局后的报表带集合。
    /// </summary>
    public List<LayoutBand> Bands { get; set; } = [];

    /// <summary>
    /// 获取或设置当前页面启用且已完成表达式求值的水印配置；未启用时为 null。
    /// </summary>
    public LayoutWatermark? Watermark { get; set; }
}

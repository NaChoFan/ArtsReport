using ArtsReport.Core;
namespace ArtsReport.Layout;
/// <summary>表示形状组件的布局绘制参数。</summary>
public sealed class ShapeLayoutContent
{
    /// <summary>获取或设置形状类型。</summary>
    public ShapeKind Kind { get; set; }

    /// <summary>获取或设置独立于模板的百分比坐标快照。多边形自动闭合，末尾无需重复首点。</summary>
    public List<ShapePoint> Points { get; set; } = [];

    /// <summary>获取或设置边框颜色。</summary>
    public string StrokeColor { get; set; } = "#000000";
    /// <summary>获取或设置填充颜色。</summary>
    public string? FillColor { get; set; }
    /// <summary>获取或设置轮廓内部的渐变或斜线画刷快照。</summary>
    public ShapeFillPattern? FillPattern { get; set; }
    /// <summary>获取或设置边框宽度。</summary>
    public double StrokeWidth { get; set; } = 1;
}

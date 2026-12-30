namespace ArtsReport.Core;

/// <summary>表示可配置边框和填充色的基础矢量形状。</summary>
public sealed class ShapeObject : ReportComponent
{
    /// <summary>获取或设置形状类型。</summary>
    public ShapeKind Kind { get; set; }

    /// <summary>获取或设置按连线顺序排列的相对顶点。折线至少两点，多边形至少三点，基础形状忽略此集合。</summary>
    public List<ShapePoint> Points { get; set; } = [];

    /// <summary>获取或设置边框颜色。</summary>
    public string StrokeColor { get; set; } = "#000000";
    /// <summary>获取或设置填充颜色；为空表示透明。</summary>
    public string? FillColor { get; set; }
    /// <summary>获取或设置轮廓内部的渐变或斜线画刷；为空时使用单色填充。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShapeFillPattern? FillPattern { get; set; }
    /// <summary>获取或设置边框宽度，单位为磅。</summary>
    public double StrokeWidth { get; set; } = 1;
}

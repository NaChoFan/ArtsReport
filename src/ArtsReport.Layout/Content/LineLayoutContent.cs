using ArtsReport.Core;

namespace ArtsReport.Layout;
/// <summary>表示直线组件的布局绘制参数。</summary>
public sealed class LineLayoutContent
{
    /// <summary>获取或设置线条颜色。</summary>
    public string Color { get; set; } = "#000000";
    /// <summary>获取或设置线宽。</summary>
    public double StrokeWidth { get; set; } = 1;
    /// <summary>获取或设置是否绘制矩形对角线；关闭时按较长边绘制水平线或垂直线。</summary>
    public bool Diagonal { get; set; } = true;
    /// <summary>获取或设置是否反向绘制。</summary>
    public bool Reverse { get; set; }
    /// <summary>获取或设置起点线帽。</summary>
    public LineCapSettings StartCap { get; set; } = new();
    /// <summary>获取或设置终点线帽。</summary>
    public LineCapSettings EndCap { get; set; } = new();
    /// <summary>获取或设置经过安全收敛的虚线节奏。</summary>
    public IReadOnlyList<double> DashPattern { get; set; } = [];
}

/// <summary>集中提供所有渲染器共用的直线端点和虚线规范化规则。</summary>
public static class LineDrawingGeometry
{
    /// <summary>按 FastReport Diagonal 语义返回 0-1 归一化端点。</summary>
    public static (double X1, double Y1, double X2, double Y2) GetEndpoints(LineLayoutContent line, double width, double height)
    {
        if (!line.Diagonal)
            return Math.Abs(width) > Math.Abs(height) ? (0, 0, 1, 0) : (0, 0, 0, 1);
        return line.Reverse ? (0, 1, 1, 0) : (0, 0, 1, 1);
    }

}

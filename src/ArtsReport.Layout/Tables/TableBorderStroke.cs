namespace ArtsReport.Layout;

/// <summary>一个已转换为输出坐标的边线笔画；坐标、线宽、图案和相位使用相同单位，不持有可变模板对象。</summary>
public sealed class TableBorderStroke
{
    internal TableBorderStroke(double x1, double y1, double x2, double y2, string color, double width,
        IReadOnlyList<double> pattern, double phase, bool squareCaps)
    {
        X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; Color = color; Width = width;
        DashPattern = pattern; DashOffset = phase; SquareCaps = squareCaps;
    }

    /// <summary>获取起点横坐标。</summary>
    public double X1 { get; }
    /// <summary>获取起点纵坐标。</summary>
    public double Y1 { get; }
    /// <summary>获取终点横坐标。</summary>
    public double X2 { get; }
    /// <summary>获取终点纵坐标。</summary>
    public double Y2 { get; }
    /// <summary>获取有效颜色。</summary>
    public string Color { get; }
    /// <summary>获取该笔画宽度，双线的每条平行笔画均使用此宽度。</summary>
    public double Width { get; }
    /// <summary>获取按线宽转换后的实段/空段交替图案；空集合表示连续线，不向外暴露可变数组。</summary>
    public IReadOnlyList<double> DashPattern { get; }
    /// <summary>获取从页面坐标原点对齐图案的正向偏移，与图案使用同一单位。</summary>
    public double DashOffset { get; }
    /// <summary>获取是否使用方形端帽；双线角点使用，虚线实段保持平端以保留点间空隙。</summary>
    public bool SquareCaps { get; }
}

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>表示对象在单一坐标轴上的起点和尺寸。</summary>
/// <param name="Start">轴向起点。</param>
/// <param name="Size">轴向尺寸。</param>
public readonly record struct DesignerAxisBounds(double Start, double Size)
{
    /// <summary>获取轴向终点。</summary>
    public double End => Start + Size;
}

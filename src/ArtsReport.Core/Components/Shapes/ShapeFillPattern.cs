namespace ArtsReport.Core;

/// <summary>定义闭合形状轮廓内的双色填充方式。</summary>
public enum ShapeFillPatternKind
{
    /// <summary>由中心向边缘过渡的椭圆渐变。</summary>
    PathGradient,
    /// <summary>沿角度变化的线性渐变。</summary>
    LinearGradient,
    /// <summary>从左下向右上延伸的斜线。</summary>
    BackwardDiagonal,
    /// <summary>从左上向右下延伸的斜线。</summary>
    ForwardDiagonal,
}

/// <summary>闭合图形专用的双色画刷，首色由形状的填充色指定，不覆盖边框或外接框。</summary>
public sealed record ShapeFillPattern
{
    /// <summary>获取或设置渐变或斜线样式。</summary>
    public ShapeFillPatternKind Kind { get; set; }

    /// <summary>获取或设置渐变终色、边缘色或斜线底色。</summary>
    public string EndColor { get; set; } = "#FFFFFF";

    /// <summary>获取或设置线性渐变角度，单位为度，顺时针为正。</summary>
    public double Angle { get; set; }

    /// <summary>获取或设置终色焦点在渐变轴上的位置，范围为零到一。</summary>
    public double Focus { get; set; } = 1;

    /// <summary>获取或设置渐变焦点处的终色混合比，范围为零到一。</summary>
    public double Contrast { get; set; } = 1;
}

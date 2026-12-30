namespace ArtsReport.Core;

/// <summary>定义矩阵明细交叉格的一枚矩形标记。位置相对格左上角，尺寸使用毫米。</summary>
public sealed class MatrixIndicatorMark
{
    /// <summary>获取或设置标记名称，供模板维护和输出定位。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置显示标记的最低聚合值，空值代表始终显示。空单元格按零计算。</summary>
    public double? Minimum { get; set; }

    /// <summary>获取或设置达到本档时已显示标记共同使用的填充色。</summary>
    public string Color { get; set; } = "#4080c0";

    /// <summary>获取或设置本标记的边框颜色。</summary>
    public string BorderColor { get; set; } = "#ffffff";

    /// <summary>获取或设置左边距，单位毫米。</summary>
    public double Left { get; set; } = 1;

    /// <summary>获取或设置顶边距，单位毫米。</summary>
    public double Top { get; set; } = 1.5;

    /// <summary>获取或设置标记宽度，单位毫米。</summary>
    public double Width { get; set; } = 2.5;

    /// <summary>获取或设置标记高度，单位毫米。</summary>
    public double Height { get; set; } = 2.5;
}

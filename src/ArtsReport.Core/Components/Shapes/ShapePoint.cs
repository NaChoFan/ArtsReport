namespace ArtsReport.Core;

/// <summary>形状组件内部的相对顶点。位置随组件等比例或非等比例缩放，不受页面单位影响。</summary>
public sealed class ShapePoint
{
    /// <summary>获取或设置从组件左边缘向右的距离，以组件宽度的百分比表示，范围 0 至 100。</summary>
    public double X { get; set; }

    /// <summary>获取或设置从组件上边缘向下的距离，以组件高度的百分比表示，范围 0 至 100。</summary>
    public double Y { get; set; }
}

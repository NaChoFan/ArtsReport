namespace ArtsReport.Core;

/// <summary>指定形状组件的几何类型。</summary>
public enum ShapeKind
{
    /// <summary>矩形。</summary>
    Rectangle,
    /// <summary>圆角矩形。</summary>
    RoundedRectangle,
    /// <summary>椭圆。</summary>
    Ellipse,
    /// <summary>上顶点三角形。</summary>
    Triangle,
    /// <summary>菱形。</summary>
    Diamond,
    /// <summary>按顶点顺序连线，首尾不闭合且不填充。</summary>
    Polyline = 5,
    /// <summary>按顶点顺序连线，首尾闭合并按填充色绘制。</summary>
    Polygon = 6,
}

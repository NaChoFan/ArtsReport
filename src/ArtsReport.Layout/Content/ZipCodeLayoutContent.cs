namespace ArtsReport.Layout;

/// <summary>表示邮政编码对象已经由布局层确定的数字、格线、定位标记和笔画。</summary>
public sealed class ZipCodeLayoutContent
{
    /// <summary>获取或设置经过表达式求值和长度限制后的纯数字邮编。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>获取或设置邮编段矩形，坐标相对于组件左上角，单位为毫米。</summary>
    public List<LayoutRectangle> Segments { get; set; } = [];

    /// <summary>获取或设置全部确定性矢量笔画。</summary>
    public List<ZipCodeLayoutStroke> Strokes { get; set; } = [];
}

/// <summary>定义邮编矢量笔画的用途。</summary>
public enum ZipCodeStrokeKind
{
    /// <summary>数字字符笔画。</summary>
    Digit,

    /// <summary>邮编段辅助网格。</summary>
    Grid,

    /// <summary>邮政自动识别定位标记。</summary>
    Marker,
}

/// <summary>表示邮编对象中的一条确定性矢量线段，坐标相对于组件左上角。</summary>
public sealed class ZipCodeLayoutStroke
{
    /// <summary>获取或设置线段用途。</summary>
    public ZipCodeStrokeKind Kind { get; set; }

    /// <summary>获取或设置起点横坐标，单位为毫米。</summary>
    public double X1 { get; set; }

    /// <summary>获取或设置起点纵坐标，单位为毫米。</summary>
    public double Y1 { get; set; }

    /// <summary>获取或设置终点横坐标，单位为毫米。</summary>
    public double X2 { get; set; }

    /// <summary>获取或设置终点纵坐标，单位为毫米。</summary>
    public double Y2 { get; set; }

    /// <summary>获取或设置笔画宽度，单位为毫米。</summary>
    public double Width { get; set; }
}

namespace ArtsReport.Core;

/// <summary>仪表。数值取自当前行，指针在指定范围内移动，超出量程时仍显示实际数值。</summary>
public sealed class GaugeObject : ReportComponent
{
    /// <summary>获取或设置仪表的几何类型。</summary>
    public GaugeKind Kind { get; set; } = GaugeKind.Radial;

    /// <summary>获取或设置量程起点。</summary>
    public double Minimum { get; set; }

    /// <summary>获取或设置量程终点，必须大于起点。</summary>
    public double Maximum { get; set; } = 100;

    /// <summary>获取或设置未绑定表达式时的静态值。</summary>
    public double Value { get; set; } = 65;

    /// <summary>获取或设置在当前报表行上下文求值的数值表达式。</summary>
    public string? Expression { get; set; }

    /// <summary>获取或设置刻度和指针主色。</summary>
    public string AccentColor { get; set; } = "#176B9F";

    /// <summary>获取或设置是否使用带数值刻度的表盘。关闭时保留早期模板的简洁读数外观。</summary>
    public bool DetailedScale { get; set; }

    /// <summary>获取或设置主刻度区间数。零表示根据表盘类型和角度确定。</summary>
    public int MajorDivisions { get; set; }

    /// <summary>获取或设置每个主刻度区间的分段数。零表示使用默认值，一表示无次刻度。</summary>
    public int MinorDivisions { get; set; }

    /// <summary>获取或设置主刻度颜色。</summary>
    public string MajorTickColor { get; set; } = "#515151";

    /// <summary>获取或设置次刻度颜色。</summary>
    public string MinorTickColor { get; set; } = "#858585";

    /// <summary>获取或设置主刻度线宽，单位为设计像素。</summary>
    public double MajorTickWidth { get; set; } = 2;

    /// <summary>获取或设置次刻度线宽，单位为设计像素。</summary>
    public double MinorTickWidth { get; set; } = 1;

    /// <summary>获取或设置主刻度长度，毫米。零表示随仪表尺寸变化。</summary>
    public double MajorTickLength { get; set; }

    /// <summary>获取或设置次刻度长度，毫米。零表示随仪表尺寸变化。</summary>
    public double MinorTickLength { get; set; }

    /// <summary>获取或设置圆形仪表从最小值至最大值的顺时针扫角，单位为度。</summary>
    public double SweepAngle { get; set; } = 270;

    /// <summary>获取或设置表盘顺时针旋转角度。零度时圆形仪表朝上、直线仪表从左向右。</summary>
    public double Rotation { get; set; }

    /// <summary>获取或设置进度条是否用定宽滑块指示当前位置。</summary>
    public bool SmallPointer { get; set; }

    /// <summary>获取或设置指针横向尺寸，毫米。连续进度的长度始终由读数决定。</summary>
    public double PointerWidth { get; set; }

    /// <summary>获取或设置指针纵向尺寸，毫米。零表示自动。</summary>
    public double PointerHeight { get; set; }

    /// <summary>获取或设置指针轮廓色，空表示不单独描边。</summary>
    public string? PointerBorderColor { get; set; }

    /// <summary>获取或设置仪表说明文字。百分比进度条以实际读数替换百分比占位文字。</summary>
    public string? LabelText { get; set; }

    /// <summary>获取或设置说明文字字体，空时继承刻度字体。</summary>
    public string? LabelFontFamily { get; set; }

    /// <summary>获取或设置说明文字字号，单位为磅。</summary>
    public double LabelFontSize { get; set; } = 9;
}

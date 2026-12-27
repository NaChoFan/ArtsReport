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
}

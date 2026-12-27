namespace ArtsReport.Core;

/// <summary>表示从组件左上角绘制到右下角或反向绘制的直线。</summary>
public sealed class LineObject : ReportComponent
{
    /// <summary>获取或设置线条颜色。</summary>
    public string Color { get; set; } = "#000000";
    /// <summary>获取或设置线宽，单位为磅。</summary>
    public double StrokeWidth { get; set; } = 1;
    /// <summary>获取或设置是否按组件矩形的两个对角点绘制；关闭时按较长方向绘制水平线或垂直线。</summary>
    public bool Diagonal { get; set; } = true;
    /// <summary>获取或设置是否从左下角绘制到右上角。</summary>
    public bool Reverse { get; set; }
    /// <summary>获取或设置起点线帽。</summary>
    public LineCapSettings StartCap { get; set; } = new();
    /// <summary>获取或设置终点线帽。</summary>
    public LineCapSettings EndCap { get; set; } = new();
    /// <summary>获取或设置自定义虚线节奏，数值按线宽倍数解释；空集合表示实线。</summary>
    public List<double> DashPattern { get; set; } = [];
}

/// <summary>定义 FastReport 直线端点支持的线帽样式。</summary>
public enum LineCapStyle
{
    /// <summary>不绘制线帽。</summary>
    None,
    /// <summary>圆形线帽。</summary>
    Circle,
    /// <summary>方形线帽。</summary>
    Square,
    /// <summary>菱形线帽。</summary>
    Diamond,
    /// <summary>箭头线帽。</summary>
    Arrow,
}

/// <summary>保存直线端点线帽的样式和相对尺寸。</summary>
public sealed class LineCapSettings
{
    /// <summary>获取或设置线帽宽度，按线宽倍数解释。</summary>
    public double Width { get; set; } = 8;
    /// <summary>获取或设置线帽高度，按线宽倍数解释。</summary>
    public double Height { get; set; } = 8;
    /// <summary>获取或设置线帽样式。</summary>
    public LineCapStyle Style { get; set; }
}

/// <summary>提供直线自定义虚线节奏的统一安全规范化入口。</summary>
public static class LineDashPattern
{
    /// <summary>取得直线和表格共用的标准节奏，数值为线宽倍数。每次均返回独立集合，双线和自定义图案没有标准节奏。</summary>
    /// <param name="style">实线、短划线、点线、点划线或双点划线。</param>
    /// <returns>可用于模板编辑的节奏，实线为空。</returns>
    /// <exception cref="ArgumentOutOfRangeException">样式无法用标准节奏表示。</exception>
    public static List<double> FromStyle(ReportBorderStyle style) => style switch
    {
        ReportBorderStyle.Solid => [], ReportBorderStyle.Dash => [3, 1], ReportBorderStyle.Dot => [1, 1],
        ReportBorderStyle.DashDot => [3, 1, 1, 1], ReportBorderStyle.DashDotDot => [3, 1, 1, 1, 1, 1],
        _ => throw new ArgumentOutOfRangeException(nameof(style), "此样式不能表示为标准直线节奏。"),
    };

    /// <summary>识别已经规范化的节奏，未精确匹配时保留自定义图案，不近似为最相似的线型。</summary>
    /// <param name="pattern">以线宽为单位的完整节奏。</param>
    /// <returns>对应的标准样式或自定义标记。</returns>
    public static ReportBorderStyle GetStyle(IReadOnlyList<double> pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (pattern.Count == 0) return ReportBorderStyle.Solid;
        foreach (ReportBorderStyle style in new[] { ReportBorderStyle.Dot, ReportBorderStyle.Dash, ReportBorderStyle.DashDot, ReportBorderStyle.DashDotDot })
            if (pattern.SequenceEqual(FromStyle(style))) return style;
        return ReportBorderStyle.Custom;
    }

    /// <summary>过滤非法、非正和过大的项，并把奇数项复制为偶数节奏。</summary>
    public static IReadOnlyList<double> Normalize(IEnumerable<double>? values)
    {
        // 奇数31项会展开成62项；再次准备/写出时不能再截成32项，必须识别自己的规范结果。
        if (values is IReadOnlyList<double> canonical && canonical.Count is > 32 and <= 64 && canonical.Count % 2 == 0 && canonical.Count / 2 % 2 == 1 &&
            canonical.All(value => double.IsFinite(value) && value is >= .1 and <= 100) && canonical.Take(canonical.Count / 2).SequenceEqual(canonical.Skip(canonical.Count / 2)))
            return canonical.ToArray();
        List<double> result = values?.Where(double.IsFinite).Where(value => value > 0).Select(value => Math.Clamp(value, .1, 100)).Take(32).ToList() ?? [];
        if (result.Count % 2 == 1) result.AddRange(result.ToArray());
        return result;
    }
}

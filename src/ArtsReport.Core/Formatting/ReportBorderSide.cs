namespace ArtsReport.Core;

/// <summary>单边颜色/像素宽度/样式覆盖；null字段继承已有统一边框配置，不改变边线是否显示。</summary>
public sealed class ReportBorderSide
{
    /// <summary>获取或设置不透明六位#RRGGBB颜色；null继承统一颜色。</summary>
    public string? Color { get; set; }
    /// <summary>获取或设置96DPI像素语义线宽；null继承统一宽度，0沿用原生最细线行为。</summary>
    public double? Width { get; set; }
    /// <summary>获取或设置原生样式覆盖；null继承单元格统一样式，显式Solid可覆盖非实线声明。</summary>
    public ReportBorderStyle? Style { get; set; }
    /// <summary>复制可变覆盖值，避免模板、布局和剪贴板共享编辑状态。</summary>
    public ReportBorderSide Clone() => new() { Color = Color, Width = Width, Style = Style };
    /// <summary>检查声明合法性；不把非法颜色/宽度/未知样式静默转为有效边框，不代表绘制能力已具备。</summary>
    public string? GetValidationError()
    {
        if (Width is { } width && (!double.IsFinite(width) || width < 0)) return "单边线宽必须为非负有限像素值。";
        if (Style is { } style && !Enum.IsDefined(style)) return "单边样式必须是已定义的边线样式。";
        if (Color is not null && (Color.Length != 7 || Color[0] != '#' || !Color.Skip(1).All(Uri.IsHexDigit))) return "单边颜色必须为不透明六位#RRGGBB。";
        return null;
    }
}

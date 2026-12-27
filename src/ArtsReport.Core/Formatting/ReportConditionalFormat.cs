namespace ArtsReport.Core;

/// <summary>
/// 表示组件的一项条件格式；条件为真时覆盖指定的显示属性，未填写的属性保持原值。
/// </summary>
public sealed class ReportConditionalFormat
{
    /// <summary>获取或设置布尔条件表达式，例如 Fields.Amount &lt; 0。</summary>
    public string Condition { get; set; } = string.Empty;

    /// <summary>获取或设置前景色覆盖值，使用 CSS 十六进制颜色；为空时不覆盖。</summary>
    public string? Foreground { get; set; }

    /// <summary>获取或设置背景色覆盖值，使用 CSS 十六进制颜色；为空时不覆盖。</summary>
    public string? Background { get; set; }

    /// <summary>获取或设置字体大小覆盖值；为空时不覆盖。</summary>
    public double? FontSize { get; set; }

    /// <summary>获取或设置字体族覆盖，空表示保持原值。</summary>
    public string? FontFamily { get; set; }
    /// <summary>获取或设置边线覆盖，空表示保持原值。</summary>
    public ReportBorderLines? BorderLines { get; set; }
    /// <summary>获取或设置边框颜色覆盖。</summary>
    public string? BorderColor { get; set; }
    /// <summary>获取或设置边框像素语义宽度覆盖。</summary>
    public double? BorderWidth { get; set; }

    /// <summary>获取或设置加粗状态覆盖值；为空时不覆盖。</summary>
    public bool? Bold { get; set; }

    /// <summary>获取或设置斜体状态覆盖值；为空时不覆盖。</summary>
    public bool? Italic { get; set; }

    /// <summary>获取或设置可见状态覆盖值；为空时不覆盖。</summary>
    public bool? Visible { get; set; }

    /// <summary>检查样式参数，不求值条件、不修改模型；空条件是可保存但不执行的草稿。</summary>
    /// <param name="allowHidden">组件可允许隐藏；当前单元格管线必须传false。</param>
    /// <returns>首个中文错误，合法时为空。</returns>
    public string? GetValidationError(bool allowHidden = true)
    {
        if (FontSize is double size && (!double.IsFinite(size) || size <= 0)) return "条件字号必须是正有限磅数，留空保持原样。";
        if (BorderWidth is double width && (!double.IsFinite(width) || width < 0)) return "条件边框宽必须是非负有限数值，留空保持原样。";
        if (BorderLines is ReportBorderLines lines && (lines & ~ReportBorderLines.All) != 0) return "条件边线包含未知标记。";
        if (!allowHidden && Visible == false) return "条件隐藏单元格尚未支持，请删除隐藏覆盖。";
        foreach (string? color in new[] { Foreground, Background, BorderColor })
            if (color is not null && !System.Text.RegularExpressions.Regex.IsMatch(color, "^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$"))
                return "条件颜色必须使用#RRGGBB或#AARRGGBB，留空保持原样。";
        return null;
    }
}

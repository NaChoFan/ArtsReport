using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>表示从 RTF 提取的连续字符样式片段。</summary>
public sealed class RichTextLayoutRun
{
    /// <summary>获取或设置片段文字。</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>获取或设置是否使用粗体。</summary>
    public bool Bold { get; set; }
    /// <summary>获取或设置是否使用斜体。</summary>
    public bool Italic { get; set; }
    /// <summary>获取或设置是否使用下划线。</summary>
    public bool Underline { get; set; }
    /// <summary>获取或设置字号，单位为磅；未声明时为空。</summary>
    public double? FontSize { get; set; }
    /// <summary>获取或设置字符级字体族；未声明时继承组件字体。</summary>
    public string? FontFamily { get; set; }
    /// <summary>获取或设置前景色，格式为 #RRGGBB；未声明时为空。</summary>
    public string? Foreground { get; set; }
    /// <summary>获取或设置字符底色，格式为#RRGGBB；空值表示不覆盖组件底色，不是段落/整格填充。</summary>
    public string? Background { get; set; }
    /// <summary>获取或设置 RTF 段落声明的对齐方式。未声明段落样式的内联片段沿用宿主原有布局。</summary>
    public TextHorizontalAlignment? ParagraphAlignment { get; set; }

    /// <summary>复制字符样式并替换文字，分行、分页和导出共用同一复制规则，不修改源片段。</summary>
    /// <param name="text">副本的新文字。</param>
    /// <returns>保持字体、字号、颜色和装饰的独立片段。</returns>
    public RichTextLayoutRun WithText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new() { Text = text, FontFamily = FontFamily, FontSize = FontSize,
            Bold = Bold, Italic = Italic, Underline = Underline, Foreground = Foreground, Background = Background,
            ParagraphAlignment = ParagraphAlignment };
    }
}

using ArtsReport.Core;

namespace ArtsReport.Layout;
/// <summary>表示求值后的复选框布局内容。</summary>
public sealed class CheckBoxLayoutContent
{
    /// <summary>获取或设置是否选中。</summary>
    public bool IsChecked { get; set; }

    /// <summary>本次准备页用于识别展开位置的主记录键。仅交给已授权的预览命令分配器，不进入模板或导出内容。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    [System.Xml.Serialization.XmlIgnore]
    public string? DetailKey { get; set; }
    /// <summary>获取或设置说明文字。</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>获取或设置勾选颜色。</summary>
    public string CheckColor { get; set; } = "#000000";

    /// <summary>获取或设置选中状态的矢量符号。</summary>
    public CheckBoxCheckedSymbol CheckedSymbol { get; set; } = CheckBoxCheckedSymbol.Check;

    /// <summary>获取或设置未选中状态的矢量符号。</summary>
    public CheckBoxUncheckedSymbol UncheckedSymbol { get; set; } = CheckBoxUncheckedSymbol.None;

    /// <summary>获取或设置符号笔画宽度倍率。</summary>
    public double CheckWidthRatio { get; set; } = 1;
}

/// <summary>提供复选框符号到结构化文本导出格式的稳定映射。</summary>
public static class CheckBoxSymbolFormatter
{
    /// <summary>返回当前状态对应的 Unicode 符号；未选中且不绘制符号时返回空字符串。</summary>
    /// <param name="content">已完成表达式求值的复选框布局内容。</param>
    /// <returns>可供 DOCX、XLSX 和纯文本导出使用的单字符符号。</returns>
    public static string GetSymbol(CheckBoxLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.IsChecked
            ? content.CheckedSymbol switch
            {
                CheckBoxCheckedSymbol.Cross => "☒",
                CheckBoxCheckedSymbol.Plus => "⊞",
                CheckBoxCheckedSymbol.Fill => "■",
                _ => "☑",
            }
            : content.UncheckedSymbol switch
            {
                CheckBoxUncheckedSymbol.Cross => "☒",
                CheckBoxUncheckedSymbol.Minus => "⊟",
                CheckBoxUncheckedSymbol.Slash => "╱",
                CheckBoxUncheckedSymbol.BackSlash => "╲",
                _ => "☐",
            };
    }
}

/// <summary>表示复选框符号在 0-1 归一化区域中的一条线段。</summary>
/// <param name="X1">起点横坐标。</param>
/// <param name="Y1">起点纵坐标。</param>
/// <param name="X2">终点横坐标。</param>
/// <param name="Y2">终点纵坐标。</param>
public readonly record struct CheckBoxSymbolLine(double X1, double Y1, double X2, double Y2);

/// <summary>提供所有矢量输出端共用的复选框符号几何，避免各格式产生不同符号语义。</summary>
public static class CheckBoxSymbolGeometry
{
    /// <summary>获取当前状态需要绘制的归一化线段。</summary>
    /// <param name="content">复选框布局内容。</param>
    /// <returns>勾号、交叉、加减号或斜线对应的线段集合。</returns>
    public static IReadOnlyList<CheckBoxSymbolLine> GetLines(CheckBoxLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.IsChecked)
        {
            return content.CheckedSymbol switch
            {
                CheckBoxCheckedSymbol.Cross => CrossLines,
                CheckBoxCheckedSymbol.Plus => PlusLines,
                CheckBoxCheckedSymbol.Fill => [],
                _ => CheckLines,
            };
        }

        return content.UncheckedSymbol switch
        {
            CheckBoxUncheckedSymbol.Cross => CrossLines,
            CheckBoxUncheckedSymbol.Minus => MinusLines,
            CheckBoxUncheckedSymbol.Slash => SlashLines,
            CheckBoxUncheckedSymbol.BackSlash => BackSlashLines,
            _ => [],
        };
    }

    /// <summary>获取当前状态是否需要填满符号区域。</summary>
    public static bool IsFilled(CheckBoxLayoutContent content) => content.IsChecked && content.CheckedSymbol == CheckBoxCheckedSymbol.Fill;

    private static readonly CheckBoxSymbolLine[] CheckLines =
    [
        new(.05, .52, .38, .88),
        new(.38, .88, .95, .12),
    ];

    private static readonly CheckBoxSymbolLine[] CrossLines = [new(.08, .08, .92, .92), new(.08, .92, .92, .08)];
    private static readonly CheckBoxSymbolLine[] PlusLines = [new(.08, .5, .92, .5), new(.5, .08, .5, .92)];
    private static readonly CheckBoxSymbolLine[] MinusLines = [new(.08, .5, .92, .5)];
    private static readonly CheckBoxSymbolLine[] SlashLines = [new(.08, .92, .92, .08)];
    private static readonly CheckBoxSymbolLine[] BackSlashLines = [new(.08, .08, .92, .92)];
}

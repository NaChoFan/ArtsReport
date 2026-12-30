using System.Globalization;
using System.Text;
using ArtsReport.Layout;
using ArtsReport.Rendering.WebMarkup;

namespace ArtsReport.Rendering;

/// <summary>为设计画布、浏览器预览和打印生成与组件短边等比的复选符号。</summary>
public static class CheckBoxSymbolSvg
{
    /// <summary>按已求值的状态绘制符号。独立复选框沿用报表组件自身的边框，带说明的复选框另有小框。</summary>
    /// <param name="content">已解析的状态、符号及颜色。说明文字由调用端单独输出。</param>
    /// <returns>仅包含固定图元、规范化颜色和数值的内联 SVG。</returns>
    public static string Create(CheckBoxLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        bool labeled = !string.IsNullOrEmpty(content.Text);
        string ink = ReportWebColor.ToCss(content.CheckColor).Trim();
        if (!((ink.Length is 4 or 5 or 7 or 9 && ink[0] == '#' && ink.Skip(1).All(Uri.IsHexDigit)) ||
              (ink.Length is > 0 and < 32 && ink.All(char.IsAsciiLetter)))) ink = "#000000";
        double ratio = double.IsFinite(content.CheckWidthRatio) ? Math.Clamp(content.CheckWidthRatio, .2, 2) : 1;
        string size = labeled ? "width:1em;height:1em;flex:none;vertical-align:middle" : "display:block;width:100%;height:100%";
        string state = content.IsChecked ? "checked" : "unchecked";
        StringBuilder svg = new();
        svg.Append($"<svg class=\"checkbox-symbol\" data-state=\"{state}\" viewBox=\"0 0 100 100\" style=\"{size};color:{ink}\" role=\"img\">");
        svg.Append($"<title>{CheckBoxSymbolFormatter.GetSymbol(content)}</title>");
        if (labeled) svg.Append("<rect x=\"4\" y=\"4\" width=\"92\" height=\"92\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"6\"/>");
        if (CheckBoxSymbolGeometry.IsFilled(content))
            svg.Append("<rect x=\"18\" y=\"18\" width=\"64\" height=\"64\" fill=\"currentColor\"/>");
        else
        {
            var lines = CheckBoxSymbolGeometry.GetLines(content);
            if (lines.Count > 0)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<path fill=\"none\" stroke=\"currentColor\" stroke-width=\"{10 * ratio:0.###}\" d=\"");
                CheckBoxSymbolLine? previous = null;
                foreach (var line in lines)
                {
                    if (previous is not { } last || last.X2 != line.X1 || last.Y2 != line.Y1)
                        svg.Append(CultureInfo.InvariantCulture, $"M{12 + line.X1 * 76:0.##} {12 + line.Y1 * 76:0.##}");
                    svg.Append(CultureInfo.InvariantCulture, $"L{12 + line.X2 * 76:0.##} {12 + line.Y2 * 76:0.##}");
                    previous = line;
                }
                svg.Append("\"/>");
            }
        }
        return svg.Append("</svg>").ToString();
    }
}

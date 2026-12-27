namespace ArtsReport.Rendering.WebMarkup;

/// <summary>在网页输出边界转换自有十六进制ARGB；模型及Skia路径继续使用原通道顺序。</summary>
internal static class ReportWebColor
{
    /// <summary>把明确的#AARRGGBB或#ARGB转换为CSS末尾alpha格式，保留其他颜色原文。</summary>
    /// <param name="value">布局颜色；null按既有标记编码惯例输出空串。</param>
    /// <returns>尚未HTML转义的CSS颜色；调用方仍须执行所在标记上下文的转义。</returns>
    internal static string ToCss(string? value)
    {
        string candidate = value?.Trim() ?? string.Empty;
        // 不解析任意CSS或文字：只有本产品与Skia共同支持的明确ARGB需要交换通道。
        if (candidate.Length is 5 or 9 && candidate[0] == '#' && candidate.Skip(1).All(Uri.IsHexDigit))
        {
            int alphaLength = candidate.Length == 5 ? 1 : 2;
            return "#" + candidate[(1 + alphaLength)..] + candidate.Substring(1, alphaLength);
        }
        return value ?? string.Empty;
    }
}

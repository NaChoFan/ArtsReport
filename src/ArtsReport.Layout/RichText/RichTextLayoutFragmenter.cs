using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ArtsReport.Layout;

/// <summary>把富文本转换为可独立渲染的安全分页片段。</summary>
internal static partial class RichTextLayoutFragmenter
{
    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "li", "h1", "h2", "h3", "h4", "h5", "h6", "br",
    };

    /// <summary>
    /// 创建富文本分页片段。纯文本按视觉行拆分；HTML 只接受完整的顶层块元素，
    /// 解析失败或包含顶层内联内容时返回空集合，由调用方保持整个对象不拆。
    /// </summary>
    public static IReadOnlyList<RichTextLayoutFragment> CreateFragments(RichTextLayoutContent content, double width, double fontSize, double lineHeight)
    {
        if (content.IsRtf || !content.IsHtml)
        {
            string plainText = RichTextPlainTextConverter.ToPlainText(content);
            if (content.OldBreakStyle)
            {
                // 旧版 RichObject 不按测量后的视觉行切开，只把作者显式输入的段落作为安全分页点。
                // 复用普通文本的显式换行规范化；关闭自动折行，保留旧模式的段落边界。
                IReadOnlyList<string> paragraphs = plainText.Length == 0 ? [string.Empty]
                    : TextLayoutLineBreaker.BreakLines(plainText, width, fontSize, false);
                return paragraphs
                    .Select((line, index) => new RichTextLayoutFragment(line, index * lineHeight, lineHeight))
                    .ToArray();
            }
            return TextLayoutLineBreaker.BreakLines(plainText, width, fontSize, true)
                .Select((line, index) => new RichTextLayoutFragment(line, index * lineHeight, lineHeight))
                .ToArray();
        }

        if (!TryParseHtmlBlocks(content.Content, out IReadOnlyList<string> blocks)) return [];
        List<RichTextLayoutFragment> fragments = [];
        double top = 0;
        foreach (string block in blocks)
        {
            string plainText = ToPlainText(block);
            int lineCount = Math.Max(1, TextLayoutLineBreaker.BreakLines(plainText, width, fontSize, true).Count);
            double height = lineCount * lineHeight;
            fragments.Add(new RichTextLayoutFragment(block, top, height));
            top += height;
        }
        return fragments;
    }

    /// <summary>把有限的基础 HTML 包装成 XML，并提取可独立渲染的完整顶层块。</summary>
    private static bool TryParseHtmlBlocks(string html, out IReadOnlyList<string> blocks)
    {
        blocks = [];
        if (string.IsNullOrWhiteSpace(html)) return true;
        try
        {
            // XML 不认识 HTML 的 nbsp 实体，也要求 void 标签闭合；这里只做不会改变标签层级的最小规范化。
            string normalized = NamedSpaceEntityRegex().Replace(html, "&#160;");
            normalized = BreakTagRegex().Replace(normalized, match => match.Value.EndsWith("/>", StringComparison.Ordinal) ? match.Value : "<br />");
            XElement root = XElement.Parse($"<root>{normalized}</root>", LoadOptions.PreserveWhitespace);
            List<string> parsed = [];
            foreach (XNode node in root.Nodes())
            {
                if (node is XText text && string.IsNullOrWhiteSpace(text.Value)) continue;
                if (node is not XElement element || !BlockElements.Contains(element.Name.LocalName)) return false;
                parsed.Add(element.ToString(SaveOptions.DisableFormatting));
            }
            blocks = parsed;
            return parsed.Count > 0;
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>提取高度估算所需的纯文本，并把常见块结束标签转换为换行。</summary>
    private static string ToPlainText(string html)
    {
        string withLines = BlockEndRegex().Replace(html, "\n");
        return WebUtility.HtmlDecode(HtmlTagRegex().Replace(withLines, string.Empty)).TrimEnd('\n');
    }

    [GeneratedRegex("&nbsp;", RegexOptions.IgnoreCase)]
    private static partial Regex NamedSpaceEntityRegex();

    [GeneratedRegex("<br\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTagRegex();

    [GeneratedRegex("<(br|/p|/div|/li|/h[1-6])\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEndRegex();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();
}

/// <summary>描述一个可独立渲染的富文本块及其在源组件中的纵向范围。</summary>
internal sealed record RichTextLayoutFragment(string Content, double Top, double Height, IReadOnlyList<RichTextMeasuredLine>? MeasuredLines = null)
{
    /// <summary>获取片段底部坐标。</summary>
    public double Bottom => Top + Height;
}

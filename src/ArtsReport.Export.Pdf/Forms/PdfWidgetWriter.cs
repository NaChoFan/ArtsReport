using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Pdf;

/// <summary>签名域和普通表单域共用的页面注释注册及 PDF 字典写入逻辑。</summary>
internal static partial class PdfWidgetWriter
{
    /// <summary>在页面直接或间接的注释数组后追加表单域，已有链接保持原顺序。</summary>
    /// <param name="objects">本次导出的对象表。</param>
    /// <param name="pageId">页面对象编号。</param>
    /// <param name="references">当页的表单域引用列表。</param>
    internal static void AttachWidgets(Dictionary<int, byte[]> objects, int pageId, string references)
    {
        string page = Encoding.Latin1.GetString(objects[pageId]);
        if (!page.Contains("/Annots", StringComparison.Ordinal))
        {
            objects[pageId] = AppendDictionaryEntry(page, $"/Annots [{references}]");
            return;
        }
        var match = AnnotationArray().Match(page);
        if (!match.Success) throw new ReportRenderingException("不支持当前 PDF 页面的注释数组结构。");
        if (match.Groups[1].Success)
        {
            int position = match.Groups[1].Index;
            objects[pageId] = Encoding.Latin1.GetBytes(page.Insert(position, $" {references} "));
            return;
        }
        int arrayId = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        string array = Encoding.Latin1.GetString(objects[arrayId]).Trim();
        if (!array.StartsWith('[') || !array.EndsWith(']')) throw new ReportRenderingException("PDF 注释引用不是有效数组。");
        objects[arrayId] = Encoding.Latin1.GetBytes(array.Insert(array.Length - 1, $" {references} "));
    }

    /// <summary>向已知由 Skia 生成的根字典或页面字典添加条目。</summary>
    /// <param name="dictionary">使用 Latin-1 无损读取的字典。</param>
    /// <param name="entry">已正确编码的追加条目。</param>
    /// <returns>追加后的对象正文。</returns>
    internal static byte[] AppendDictionaryEntry(string dictionary, string entry)
    {
        int close = dictionary.LastIndexOf(">>", StringComparison.Ordinal);
        if (close < 0) throw new ReportRenderingException("PDF 交互表单目标字典缺少结束标记。");
        return Encoding.Latin1.GetBytes(dictionary.Insert(close, " " + entry + " "));
    }

    /// <summary>仅匹配 Skia 输出的直接引用数组或零代间接数组对象。</summary>
    /// <returns>定位注释数组末尾或间接对象编号的表达式。</returns>
    [GeneratedRegex(@"/Annots\s*(?:\[(?:\s*\d+\s+0\s+R)*\s*(\])|(\d+)\s+0\s+R)")]
    private static partial Regex AnnotationArray();
}
